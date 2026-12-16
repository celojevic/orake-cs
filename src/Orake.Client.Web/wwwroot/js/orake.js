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
    load: function (key) {
        return window.localStorage.getItem(key);
    },
    store: function (key, base64) {
        try {
            window.localStorage.setItem(key, base64);
        } catch (e) {
            console.warn('Could not save ' + key + ': ' + e);
        }
    }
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
    window.requestAnimationFrame(tickJS);
};

// Keep arrow keys, space and the wheel from scrolling the page.
window.addEventListener('keydown', function (event) {
    if ([32, 37, 38, 39, 40].indexOf(event.keyCode) > -1) {
        event.preventDefault();
    }
});
window.addEventListener('wheel', function (event) {
    event.preventDefault();
}, { passive: false });

// The game stream over a Player.IO room (see PlayerIOConnector.cs): "p" messages carry bytes either way, and "join"
// tells the room the client is listening.
window.orakePlayerIO = {
    connection: null,
    connect: function (gameId, roomType, roomId, listener) {
        PlayerIO.useSecureApiRequests = location.protocol === 'https:';
        var userId = 'guest-' + Math.random().toString(36).slice(2, 14);
        PlayerIO.authenticate(gameId, 'public', { userId: userId }, {}, function (client) {
            client.multiplayer.useSecureConnections = location.protocol === 'https:';
            client.multiplayer.createJoinRoom(roomId, roomType, true, null, null, function (connection) {
                window.orakePlayerIO.connection = connection;
                connection.addMessageCallback('p', function (message) {
                    listener.invokeMethod('Receive', new Uint8Array(message.getByteArray(0)));
                });
                connection.addDisconnectCallback(function () {
                    window.orakePlayerIO.connection = null;
                    listener.invokeMethod('Disconnected');
                });
                connection.send('join');
                listener.invokeMethod('Connected');
            }, function (error) {
                listener.invokeMethod('Failed', String(error && error.message || error));
            });
        }, function (error) {
            listener.invokeMethod('Failed', String(error && error.message || error));
        });
    },
    send: function (bytes) {
        var connection = window.orakePlayerIO.connection;
        if (!connection) {
            return false;
        }
        connection.send('p', bytes);
        return true;
    },
    disconnect: function () {
        var connection = window.orakePlayerIO.connection;
        window.orakePlayerIO.connection = null;
        if (connection) {
            connection.disconnect();
        }
    }
};
