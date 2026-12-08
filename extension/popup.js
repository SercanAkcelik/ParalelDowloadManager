// Açılır pencere ayarları. Hiçbir değer loglanmaz.
"use strict";

var ALL_SITES = { origins: ["http://*/*", "https://*/*"] };

function el(id) { return document.getElementById(id); }

function save(patch) {
  return extensionApi.storage.local.set(patch);
}

function initRefresh() {
  var box = el("refreshNext");
  var hint = el("refreshHint");
  var timer;
  function render(until) {
    clearTimeout(timer);
    var remaining = until - Date.now();
    box.checked = remaining > 0;
    box.disabled = false;
    hint.textContent = box.checked
      ? "Sonraki indirme bekleniyor. BoltFetch yeni adresi uygulamak için onay isteyecek."
      : "Tek kullanımlık, 2 dakika açık kalır.";
    if (remaining > 0) { timer = setTimeout(sync, remaining); }
  }
  async function sync(message) {
    try {
      var result = await extensionApi.runtime.sendMessage(message || { kind: "refreshStatus" });
      if (!result || result.error) { throw new Error(); }
      render(result.until);
    } catch (e) {
      box.checked = false;
      box.disabled = false;
      hint.textContent = "Güncelleme modu okunamadı.";
    }
  }
  box.addEventListener("change", function () {
    box.disabled = true;
    sync({ kind: "setRefresh", enabled: box.checked });
  });
  extensionApi.storage.onChanged.addListener(function (changes, area) {
    if (area === "session" && changes.refreshUntil) { sync(); }
  });
  sync();
}

async function init() {
  initRefresh();
  var s = await loadSettings();
  el("autoCapture").checked = s.autoCapture;
  el("extensions").value = s.extensions;
  el("minSizeMb").value = s.minSizeMb;
  el("autoStart").checked = s.autoStart;

  // İzin kullanıcı tarafından tarayıcıdan geri alınmış olabilir.
  var granted = false;
  try { granted = await extensionApi.permissions.contains(ALL_SITES); } catch (e) { granted = false; }
  el("sendCookies").checked = s.sendCookies && granted;
  if (s.sendCookies && !granted) { await save({ sendCookies: false }); }

  var stored = await extensionApi.storage.local.get("lastError");
  if (stored.lastError) {
    el("error").textContent = stored.lastError;
    el("error").hidden = false;
  }
  extensionApi.action.setBadgeText({ text: "" });
  extensionApi.action.setTitle({ title: "BoltFetch" });

  el("autoCapture").addEventListener("change", function () { save({ autoCapture: el("autoCapture").checked }); });
  el("autoStart").addEventListener("change", function () { save({ autoStart: el("autoStart").checked }); });
  el("extensions").addEventListener("change", function () { save({ extensions: parseExtensions(el("extensions").value).join(",") }); });
  el("minSizeMb").addEventListener("change", function () {
    var n = Math.max(0, Number(el("minSizeMb").value) || 0);
    el("minSizeMb").value = n;
    save({ minSizeMb: n });
  });

  // permissions.request kullanıcı hareketinin (tıklama) içinde, ilk await'ten önce çağrılmalı.
  el("sendCookies").addEventListener("click", function () {
    var box = el("sendCookies");
    if (box.checked) {
      extensionApi.permissions.request(ALL_SITES).then(function (ok) {
        box.checked = !!ok;
        return save({ sendCookies: !!ok });
      }, function () {
        box.checked = false;
        return save({ sendCookies: false });
      });
    } else {
      save({ sendCookies: false }).then(function () {
        return extensionApi.permissions.remove(ALL_SITES);
      }).catch(function () { /* izin zaten yok */ });
    }
  });
}

init();
