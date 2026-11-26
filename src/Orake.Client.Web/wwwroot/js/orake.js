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
