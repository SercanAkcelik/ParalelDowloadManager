// Açılır pencere: ayarlar chrome.storage.local'da. Hiçbir değer loglanmaz.
"use strict";

var ALL_SITES = { origins: ["http://*/*", "https://*/*"] };

function el(id) { return document.getElementById(id); }

function save(patch) {
  return chrome.storage.local.set(patch);
}

async function init() {
  var s = await loadSettings();
  el("autoCapture").checked = s.autoCapture;
  el("extensions").value = s.extensions;
  el("minSizeMb").value = s.minSizeMb;
  el("autoStart").checked = s.autoStart;

  // İzin kullanıcı tarafından tarayıcıdan geri alınmış olabilir.
  var granted = false;
  try { granted = await chrome.permissions.contains(ALL_SITES); } catch (e) { granted = false; }
  el("sendCookies").checked = s.sendCookies && granted;
  if (s.sendCookies && !granted) { await save({ sendCookies: false }); }

  var stored = await chrome.storage.local.get("lastError");
  if (stored.lastError) {
    el("error").textContent = stored.lastError;
    el("error").hidden = false;
  }
  chrome.action.setBadgeText({ text: "" });
  chrome.action.setTitle({ title: "BoltFetch" });

  el("autoCapture").addEventListener("change", function () { save({ autoCapture: el("autoCapture").checked }); });
  el("autoStart").addEventListener("change", function () { save({ autoStart: el("autoStart").checked }); });
  el("extensions").addEventListener("change", function () { save({ extensions: parseExtensions(el("extensions").value).join(",") }); });
  el("minSizeMb").addEventListener("change", function () {
    var n = Math.max(0, Number(el("minSizeMb").value) || 0);
    el("minSizeMb").value = n;
    save({ minSizeMb: n });
  });

  // permissions.request kullanıcı hareketinin (tıklama) içinde, ilk await'ten önce çağrılmalı.
  el("sendCookies").addEventListener("change", function () {
    var box = el("sendCookies");
    if (box.checked) {
      chrome.permissions.request(ALL_SITES).then(function (ok) {
        box.checked = !!ok;
        return save({ sendCookies: !!ok });
      }, function () {
        box.checked = false;
        return save({ sendCookies: false });
      });
    } else {
      save({ sendCookies: false }).then(function () {
        return chrome.permissions.remove(ALL_SITES);
      }).catch(function () { /* izin zaten yok */ });
    }
  });
}

init();
