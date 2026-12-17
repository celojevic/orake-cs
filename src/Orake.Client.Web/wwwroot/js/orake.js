// Called from WebFiles (C#) while a frame is running, so reads are synchronous.
window.orakeFiles = {
    // The file's bytes, or null. A synchronous request can't ask for binary, so the text is read as single bytes.
    read: function (url) {
        var xhr = new XMLHttpRequest();
        xhr.open('GET', url, false);
        xhr.overrideMimeType('text/plain; charset=x-user-defined');
        try {
            xhr.send(null);
        } catch (e) {
            return null;
        }
        if (xhr.status !== 200) {
            return null;
        }
        var text = xhr.responseText;
        var bytes = new Uint8Array(text.length);
        for (var i = 0; i < text.length; i++) {
            bytes[i] = text.charCodeAt(i) & 0xff;
        }
        return bytes;
    },
    // Downloads a file in the background and hands its bytes (or null) to WebFiles.Fetched.
    fetch: function (url, key, files) {
        fetch(url).then(function (response) {
            if (!response.ok) {
                throw new Error(response.status + ' ' + response.statusText);
            }
            return response.arrayBuffer();
        }).then(function (buffer) {
            files.invokeMethod('Fetched', key, new Uint8Array(buffer));
        }, function (error) {
            console.warn('Could not download ' + url + ': ' + error);
            files.invokeMethod('Fetched', key, null);
        });
    },
    // Browsers may refuse storage to a page in another site's frame (itch.io shows games in one); the game then keeps
    // its settings for the session only.
    load: function (key) {
        try {
            return window.localStorage.getItem(key);
        } catch (e) {
            return null;
        }
    },
    store: function (key, base64) {
        try {
            window.localStorage.setItem(key, base64);
        } catch (e) {
            console.warn('Could not save ' + key + ': ' + e);
        }
    }
};

// The page's own options (its orake-options meta tag), before the query string's.
window.orakeDefaultOptions = function () {
    var meta = document.querySelector('meta[name="orake-options"]');
    return meta ? meta.content : '';
};

// KNI's Blazor game loop: one game tick per animation frame.
function tickJS() {
    window.theInstance.invokeMethod('TickDotNet');
    window.requestAnimationFrame(tickJS);
}

window.initRenderJS = (instance) => {
    window.theInstance = instance;
    var canvas = document.getElementById('theCanvas');
    var holder = document.getElementById('canvasHolder');
    canvas.width = holder.clientWidth;
    canvas.height = holder.clientHeight;
    canvas.addEventListener('contextmenu', e => e.preventDefault());
    // The game reads input only while its window has the focus (KNI follows window focus and blur); clicking the
    // game takes it back, e.g. after clicking the itch.io page around the game's frame.
    canvas.addEventListener('pointerdown', () => window.focus());
    window.requestAnimationFrame(tickJS);
};

// Makes KNI fit the canvas to the window, as on a resize: after the game tick that asks, which is still running.
window.orakeFitCanvas = function () {
    setTimeout(function () {
        window.dispatchEvent(new Event('resize'));
    }, 0);
};

// Keep arrow keys, space and the wheel from scrolling the page, and Tab from moving the focus out of the game (which
// then ignores input), so it moves between the game's text boxes.
window.addEventListener('keydown', function (event) {
    if ([9, 32, 37, 38, 39, 40].indexOf(event.keyCode) > -1) {
        event.preventDefault();
    }
});
window.addEventListener('wheel', function (event) {
    event.preventDefault();
}, { passive: false });

// Player.IO (see PlayerIOConnector.cs): one guest login per page, for the game files in GameFS and the world room.
// In the room, "p" messages carry the game stream's bytes either way, and "join" tells the room the client listens.
window.orakePlayerIO = {
    client: null,
    // Logs in; the login carries where each GameFS file is served from now (the CDN, and the newest version's name).
    login: function (gameId) {
        var secure = location.protocol === 'https:';
        PlayerIO.useSecureApiRequests = secure;
        var userId = 'guest-' + Math.random().toString(36).slice(2, 14);
        return new Promise(function (resolve, reject) {
            PlayerIO.authenticate(gameId, 'public', { userId: userId }, {}, function (client) {
                client.multiplayer.useSecureConnections = secure;
                window.orakePlayerIO.client = client;
                resolve();
            }, function (error) {
                reject(new Error(String(error && error.message || error)));
            });
        });
    },
    // The URL of a GameFS file, such as '/data/graphics/gui/1.png'.
    fileUrl: function (path) {
        return encodeURI(window.orakePlayerIO.client.gameFS.getUrl(path, true));
    },
    // Each connection has an id, so a late callback or close of an old one (after a logout) can't touch the next.
    connections: {},
    nextId: 1,
    connect: function (roomType, roomId, listener) {
        var self = window.orakePlayerIO;
        var id = self.nextId++;
        self.connections[id] = null;
        self.client.multiplayer.createJoinRoom(roomId, roomType, true, null, null, function (connection) {
            if (!(id in self.connections)) {
                connection.disconnect(); // closed before it was up
                return;
            }
            self.connections[id] = connection;
            connection.addMessageCallback('p', function (message) {
                listener.invokeMethod('Receive', new Uint8Array(message.getByteArray(0)));
            });
            connection.addDisconnectCallback(function () {
                delete self.connections[id];
                listener.invokeMethod('Disconnected');
            });
            connection.send('join');
            listener.invokeMethod('Connected');
        }, function (error) {
            delete self.connections[id];
            listener.invokeMethod('Failed', String(error && error.message || error));
        });
        return id;
    },
    send: function (id, bytes) {
        var connection = window.orakePlayerIO.connections[id];
        if (!connection) {
            return false;
        }
        connection.send('p', bytes);
        return true;
    },
    disconnect: function (id) {
        var connection = window.orakePlayerIO.connections[id];
        delete window.orakePlayerIO.connections[id];
        if (connection) {
            connection.disconnect();
        }
    }
};
