// Ortak sabitler ve ayarlar (servis çalışanı importScripts ile, açılır pencere <script> ile yükler).
// Cookie, referer ve URL değerleri hiçbir yerde loglanmaz.
"use strict";

var BOLTFETCH_HOST = "com.boltfetch.host";
var REFRESH_WINDOW_MS = 2 * 60 * 1000;

var DEFAULT_SETTINGS = {
  autoCapture: false,
  extensions: "zip,rar,7z,tar,gz,exe,msi,iso,dmg,pkg,deb,apk,mp4,mkv,avi,mov,mp3,flac,pdf",
  minSizeMb: 1,
  sendCookies: false,
  autoStart: false
};

function loadSettings() {
  return chrome.storage.local.get(DEFAULT_SETTINGS).then(function (s) {
    return Object.assign({}, DEFAULT_SETTINGS, s);
  });
}

function parseExtensions(text) {
  return String(text || "")
    .split(/[\s,;]+/)
    .map(function (e) { return e.replace(/^\./, "").toLowerCase(); })
    .filter(function (e) { return e.length > 0; });
}
