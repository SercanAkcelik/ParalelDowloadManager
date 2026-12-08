// Açılır pencere ayarları. Hiçbir değer loglanmaz.
"use strict";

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

function initMedia() {
  var box = el("detectMedia");
  var hint = el("mediaHint");
  var list = el("mediaList");
  var status = el("mediaStatus");
  var changing = false;
  var sending = false;
  var revision = 0;

  function setStatus(message) {
    status.textContent = message;
    status.hidden = !message;
  }

  function render(result) {
    box.checked = result.enabled;
    hint.textContent = result.enabled
      ? (result.entries.length ? "Algılamayı kapatmak site iznini ve cookie aktarımını da kapatır."
        : "Henüz video algılanmadı. Videoyu oynatın veya sayfayı yenileyin. Kapatırsanız site izni ve cookie aktarımı da kapanır.")
      : "Algılama kapalı. Açmak için tüm sitelere erişim izni verin.";

    list.replaceChildren();
    for (var entry of result.entries) {
      var row = document.createElement("li");
      var title = document.createElement("strong");
      title.className = "media-title";
      var address = new URL(entry.url);
      title.textContent = entry.kind.toUpperCase() + " · " + (result.pageTitle || address.hostname);
      var url = document.createElement("span");
      url.className = "media-url";
      url.textContent = address.host + address.pathname;
      var button = document.createElement("button");
      button.type = "button";
      button.className = "media-download";
      button.textContent = "BoltFetch ile indir";
      button.disabled = sending;
      row.append(title, url, button);
      button.addEventListener("click", send.bind(null, result.tabId, entry.url));
      list.append(row);
    }
  }

  async function sync() {
    if (changing) { return; }
    var reading = ++revision;
    try {
      var result = await extensionApi.runtime.sendMessage({ kind: "mediaStatus" });
      if (!result || result.error) { throw new Error(); }
      if (reading === revision) { render(result); }
    } catch (e) {
      if (reading === revision) {
        box.checked = false;
        list.replaceChildren();
        hint.textContent = "Video algılama durumu okunamadı.";
      }
    } finally {
      if (reading === revision) { box.disabled = false; }
    }
  }

  async function send(tabId, url) {
    sending = true;
    list.querySelectorAll("button").forEach(function (button) { button.disabled = true; });
    setStatus("BoltFetch'e gönderiliyor…");
    try {
      var result = await extensionApi.runtime.sendMessage({ kind: "sendMedia", tabId: tabId, url: url });
      setStatus(result?.ok ? "BoltFetch'e gönderildi." : result?.error || "BoltFetch'e gönderilemedi.");
    } catch (e) {
      setStatus("BoltFetch'e gönderilemedi.");
    } finally {
      sending = false;
      sync();
    }
  }

  box.addEventListener("click", async function () {
    changing = true;
    box.disabled = true;
    ++revision;
    setStatus("");
    try {
      var enable = box.checked;
      if (enable && !(await extensionApi.permissions.request(MEDIA_PERMISSIONS))) {
        setStatus("Site erişimi izni verilmedi.");
        return;
      }
      var result = await extensionApi.runtime.sendMessage({ kind: "setMedia", enabled: enable });
      if (!result || result.error) { throw new Error(); }
    } catch (e) {
      setStatus("Video algılama ayarı değiştirilemedi.");
    } finally {
      changing = false;
      sync();
    }
  });

  extensionApi.storage.onChanged.addListener(function (changes, area) {
    if ((area === "session" && Object.keys(changes).some(function (key) { return key.startsWith(MEDIA_TAB_PREFIX); }))
        || (area === "local" && changes.detectMedia)) { sync(); }
  });
  sync();
}

// Etkin sekme YouTube izleme sayfasıysa tek tıkla indirme (yalnız activeTab izni; adresi arka plan kendisi okur).
function initYouTube() {
  var section = el("youtubeSection");
  var button = el("youtubeDownload");
  var status = el("youtubeStatus");

  function setStatus(message) {
    status.textContent = message;
    status.hidden = !message;
  }

  button.addEventListener("click", async function () {
    button.disabled = true;
    setStatus("BoltFetch'e gönderiliyor…");
    try {
      var result = await extensionApi.runtime.sendMessage({ kind: "sendYouTube" });
      setStatus(result?.ok ? "BoltFetch'e gönderildi." : result?.error || "BoltFetch'e gönderilemedi.");
    } catch (e) {
      setStatus("BoltFetch'e gönderilemedi.");
    } finally {
      button.disabled = false;
    }
  });

  extensionApi.runtime.sendMessage({ kind: "youtubeStatus" }).then(function (result) {
    section.hidden = result?.available !== true;
  }, function () { section.hidden = true; });
}

async function init() {
  initRefresh();
  initMedia();
  initYouTube();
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
  extensionApi.runtime.sendMessage({ kind: "acknowledgeError" }).catch(function () {});

  el("autoCapture").addEventListener("change", function () { save({ autoCapture: el("autoCapture").checked }); });
  el("autoStart").addEventListener("change", function () { save({ autoStart: el("autoStart").checked }); });
  el("extensions").addEventListener("change", function () { save({ extensions: parseExtensions(el("extensions").value).join(",") }); });
  el("minSizeMb").addEventListener("change", function () {
    var n = Math.max(0, Number(el("minSizeMb").value) || 0);
    el("minSizeMb").value = n;
    save({ minSizeMb: n });
  });

  // permissions.request kullanıcı hareketinin (tıklama) içinde, ilk await'ten önce çağrılmalı.
  extensionApi.storage.onChanged.addListener(function (changes, area) {
    if (area === "local" && changes.sendCookies) {
      el("sendCookies").checked = changes.sendCookies.newValue === true;
    }
  });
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
      extensionApi.runtime.sendMessage({ kind: "disableCookies" }).catch(function () {});
    }
  });
}

init();
