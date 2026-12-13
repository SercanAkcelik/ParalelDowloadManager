// Ortak sabitler ve ayarlar.
// Cookie, referer ve URL değerleri hiçbir yerde loglanmaz.
"use strict";

var extensionApi = globalThis.browser || globalThis.chrome;

var BOLTFETCH_HOST = "com.boltfetch.host";
var REFRESH_WINDOW_MS = 2 * 60 * 1000;
var ALL_SITES = { origins: ["http://*/*", "https://*/*"] };
var MEDIA_PERMISSIONS = { origins: ALL_SITES.origins, permissions: ["webRequest"] };
var MEDIA_TAB_PREFIX = "mediaTab:";

var DEFAULT_SETTINGS = {
  autoCapture: true,
  extensions: "zip,rar,7z,tar,gz,exe,msi,iso,dmg,pkg,deb,apk,mp4,mkv,avi,mov,mp3,flac,pdf,bin,dat,img,bz2,xz,tgz,zst,cab,msix,appx,jar,webm,wmv,flv,m4v,m4a,aac,wav,ogg,epub",
  minSizeMb: 1,
  sendCookies: false
};

function loadSettings() {
  return extensionApi.storage.local.get(DEFAULT_SETTINGS).then(function (s) {
    return Object.assign({}, DEFAULT_SETTINGS, s);
  });
}

function parseExtensions(text) {
  return String(text || "")
    .split(/[\s,;]+/)
    .map(function (e) { return e.replace(/^\./, "").toLowerCase(); })
    .filter(function (e) { return e.length > 0; });
}
