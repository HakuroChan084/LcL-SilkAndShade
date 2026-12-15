mergeInto(LibraryManager.library, {
  LcLMipLimit: function () { return Module.viewerMipLimit || 0; },
  LcLRequestMip: function (name, width) {
    var key = UTF8ToString(name) + "-" + width;
    Module.viewerMip = null;
    Module.viewerMipSize = 0;
    Module.loadViewerMip(key).then(function (bytes) {
      if (bytes.length !== width * width * 4) throw new Error("Invalid mip size");
      Module.viewerMip = bytes;
      Module.viewerMipSize = bytes.length;
    }).catch(function (error) {
      console.warn("Texture detail unavailable", key, error);
      Module.viewerMipSize = -1;
    });
  },
  LcLMipSize: function () { return Module.viewerMipSize; },
  LcLCopyMip: function (destination) {
    HEAPU8.set(Module.viewerMip, destination);
    Module.viewerMip = null;
  },
  LcLRequestActor: function (name) {
    var id = UTF8ToString(name);
    Module.viewerActorBytes = null;
    Module.viewerActorSize = 0;
    // The unsealed local build serves the same bundles next to the player.
    var request = Module.loadViewerActor ? Module.loadViewerActor(id) :
      fetch("Build/" + id.toLowerCase() + ".bundle", { cache: "no-cache" }).then(function (response) {
        if (!response.ok) throw new Error("HTTP " + response.status);
        return response.arrayBuffer();
      });
    request.then(function (data) {
      if (!data.byteLength) throw new Error("Empty character bundle");
      Module.viewerActorBytes = new Uint8Array(data);
      Module.viewerActorSize = data.byteLength;
    }).catch(function (error) {
      console.error("Character download failed", id, error);
      Module.viewerActorSize = -1;
    });
  },
  LcLActorSize: function () { return Module.viewerActorSize; },
  LcLCopyActor: function (destination) {
    HEAPU8.set(Module.viewerActorBytes, destination);
    Module.viewerActorBytes = null;
  },
  LcLViewerTouchMouse: function () {
    return Module['canvas']['viewerTouchMouse'] ? 1 : 0;
  },
  LcLTrackHemRelease: function (active) {
    var canvas = Module['canvas'];
    if (!active) {
      if (canvas.viewerHemMouseUp) window.removeEventListener('mouseup', canvas.viewerHemMouseUp, true);
      canvas.viewerHemRelease = null;
      return;
    }
    canvas.viewerHemRelease = null;
    if (!canvas.viewerHemMouseUp) {
      canvas.viewerHemMouseUp = function (event) {
        if (event.button !== 0 || canvas.viewerHemRelease) return;
        var rect = canvas.getBoundingClientRect();
        if (rect.width && rect.height) canvas.viewerHemRelease = [
          (event.clientX - rect.left) / rect.width, (rect.bottom - event.clientY) / rect.height
        ];
      };
    }
    window.addEventListener('mouseup', canvas.viewerHemMouseUp, true);
  },
  LcLReadHemRelease: function (x, y) {
    var point = Module['canvas'].viewerHemRelease;
    if (!point) return 0;
    HEAPF32[x >> 2] = point[0];
    HEAPF32[y >> 2] = point[1];
    return 1;
  },
  LcLReducedMotion: function () {
    return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 1 : 0;
  },
  LcLDownloadViewerPng: function (data, length, name) {
    var url, link;
    try {
      var png = new Blob([HEAPU8.slice(data, data + length)], { type: 'image/png' });
      url = URL.createObjectURL(png);
      link = document.createElement('a');
      link.href = url;
      link.download = UTF8ToString(name);
      document.body.appendChild(link);
      link.click();
      return 1;
    } catch (error) {
      console.error('Could not download screenshot', error);
      return 0;
    } finally {
      if (link) link.remove();
      if (url) setTimeout(function () { URL.revokeObjectURL(url); }, 30000);
    }
  },
  LcLCreatorLinksVisible: function (visible) {
    if (window.viewerCreatorLinks) window.viewerCreatorLinks.setVisible(visible !== 0);
  },
  LcLSceneReady: function () {
    if (window.brandLoading) window.brandLoading.ready();
    if (window.viewerCreatorLinks) window.viewerCreatorLinks.ready();
  }
});
