// BoltFetch MV3 arka plan betiği. Cookie/referer/URL değerleri loglanmaz.
"use strict";

if (typeof importScripts === "function") {
  importScripts("settings.js");
}

var MENU_ID = "boltfetch-download";
var SEND_TIMEOUT_MS = 20000;
var MAX_COOKIE_LENGTH = 32 * 1024;
var MAX_REFERER_LENGTH = 8 * 1024;
var MAX_URL_LENGTH = 8 * 1024;
var MAX_FILENAME_LENGTH = 255;
var refreshStateQueue = Promise.resolve();

// Tek kullanımlık modu okuma ve tüketme arka plan betiğinde sıraya alınır.
function withRefreshState(action) {
  var result = refreshStateQueue.then(async function () {
    var stored = await extensionApi.storage.session.get("refreshUntil");
    return action(stored.refreshUntil > Date.now() ? stored.refreshUntil : 0);
  });
  refreshStateQueue = result.catch(function () {});
  return result;
}

extensionApi.runtime.onMessage.addListener(function (message, sender, respond) {
  if (sender.url !== extensionApi.runtime.getURL("popup.html")
      || (message?.kind !== "refreshStatus" && message?.kind !== "setRefresh")) {
    return;
  }
  withRefreshState(async function (until) {
    if (message.kind === "setRefresh") {
      until = message.enabled === true ? Date.now() + REFRESH_WINDOW_MS : 0;
      await extensionApi.storage.session.set({ refreshUntil: until });
    }
    return until;
  }).then(function (until) { respond({ until: until }); }, function () { respond({ error: true }); });
  return true;
});

function isHttpUrl(text) {
  if (typeof text !== "string" || text.length === 0 || text.length > MAX_URL_LENGTH) {
    return false;
  }
  try {
    var u = new URL(text);
    return (u.protocol === "http:" || u.protocol === "https:") && u.username === "" && u.password === "";
  } catch (e) {
    return false;
  }
}

function showError(message) {
  extensionApi.action.setBadgeBackgroundColor({ color: "#C62828" });
  extensionApi.action.setBadgeText({ text: "!" });
  extensionApi.action.setTitle({ title: "BoltFetch: " + message });
  extensionApi.storage.local.set({ lastError: message });
}

function clearError() {
  extensionApi.action.setBadgeText({ text: "" });
  extensionApi.action.setTitle({ title: "BoltFetch" });
  extensionApi.storage.local.remove("lastError");
}

function describeError(err) {
  var raw = err && err.message ? String(err.message) : "";
  if (/not found|no such native application/i.test(raw)) {
    return "BoltFetch ana bilgisayar uygulaması bulunamadı. BoltFetch'te Ayarlar > Tarayıcı entegrasyonu > Kaydet'i kullanın.";
  }
  if (/forbidden|not allowed/i.test(raw)) {
    return "BoltFetch bu uzantıya izin vermiyor (uzantı kimliği eşleşmiyor).";
  }
  if (raw === "timeout") {
    return "BoltFetch yanıt vermedi.";
  }
  return "BoltFetch'e ulaşılamadı.";
}

// Yanıt biçimi: { ok, error? }. Dönüş: { ok:true } ya da { ok:false, error:"genel mesaj" }.
function sendToHost(message) {
  var timer;
  var timeout = new Promise(function (resolve) {
    timer = setTimeout(function () { resolve({ ok: false, error: "BoltFetch yanıt vermedi." }); }, SEND_TIMEOUT_MS);
  });
  var call = new Promise(function (resolve) {
    try {
      extensionApi.runtime.sendNativeMessage(BOLTFETCH_HOST, message).then(function (resp) {
        if (resp && resp.ok === true) {
          resolve({ ok: true });
        } else {
          resolve({ ok: false, error: resp && typeof resp.error === "string" && resp.error ? "BoltFetch: " + resp.error : "BoltFetch isteği kabul etmedi." });
        }
      }, function (err) {
        resolve({ ok: false, error: describeError(err) });
      });
    } catch (e) {
      resolve({ ok: false, error: describeError(e) });
    }
  });
  return Promise.race([call, timeout]).then(function (r) {
    clearTimeout(timer);
    return r;
  });
}

function isPlainCookieHeader(text) {
  return text.length > 0 && text.length <= MAX_COOKIE_LENGTH && /^[\x20-\x7E]*$/.test(text);
}

// Cookie seçeneği açık ve izin varsa: { cookie?, referer? }; aksi halde ikisi de yok.
async function buildCredentials(settings, url, referer) {
  var result = {};
  if (!settings.sendCookies) {
    return result;
  }
  var origin;
  try {
    origin = new URL(url).origin + "/*";
  } catch (e) {
    return result;
  }
  var granted = false;
  try {
    granted = await extensionApi.permissions.contains({ origins: [origin] });
  } catch (e) {
    granted = false;
  }
  if (!granted) {
    return result;
  }
  try {
    var cookies = await extensionApi.cookies.getAll({ url: url });
    var header = cookies.map(function (c) { return c.name + "=" + c.value; }).join("; ");
    if (isPlainCookieHeader(header)) {
      result.cookie = header;
    }
  } catch (e) {
    // cookie alınamadı: gönderilmez
  }
  if (isHttpUrl(referer) && referer.length <= MAX_REFERER_LENGTH) {
    result.referer = referer;
  }
  return result;
}

function baseName(path) {
  var parts = String(path || "").split(/[\\/]/);
  return parts[parts.length - 1] || "";
}

function isValidFileName(name) {
  var t = name.trim();
  return t.length > 0 && t.length <= MAX_FILENAME_LENGTH
    && t.replace(/\./g, "").length > 0
    && !/[\x00-\x1F\x7F-\x9F:<>|?*"\/\\]/.test(t);
}

async function sendDownload(url, referer, fileName, settings, refresh, size) {
  var msg = { v: 1, url: url, start: !!settings.autoStart };
  if (refresh) {
    msg.refresh = true;
    msg.start = false;
  }
  if (Number.isSafeInteger(size) && size > 0) { msg.size = size; }
  var creds = await buildCredentials(settings, url, referer);
  if (creds.cookie) { msg.cookie = creds.cookie; }
  if (creds.referer) { msg.referer = creds.referer; }
  if (fileName && isValidFileName(fileName)) { msg.fileName = fileName.trim(); }
  return sendToHost(msg);
}

// ---- Bağlam menüsü ----

function createMenu() {
  // Geri çağırmalı removeAll, Chrome 110'da da çalışır.
  chrome.contextMenus.removeAll(function () {
    extensionApi.contextMenus.create({
      id: MENU_ID,
      title: "BoltFetch ile indir",
      contexts: ["link", "image", "video", "audio"]
    });
  });
}

extensionApi.runtime.onInstalled.addListener(createMenu);
extensionApi.runtime.onStartup.addListener(createMenu);

extensionApi.contextMenus.onClicked.addListener(async function (info) {
  if (info.menuItemId !== MENU_ID) {
    return;
  }
  var url = info.linkUrl || info.srcUrl;
  if (!isHttpUrl(url)) {
    showError("Yalnız http/https bağlantıları indirilebilir.");
    return;
  }
  try {
    var refresh = await withRefreshState(async function (until) {
      if (!until) { return false; }
      await extensionApi.storage.session.remove("refreshUntil");
      return true;
    });
    var settings = await loadSettings();
    var result = await sendDownload(url, info.frameUrl || info.pageUrl, null, settings, refresh);
    if (result.ok) {
      clearError();
    } else {
      showError(result.error);
    }
  } catch (e) {
    showError("BoltFetch'e gönderilemedi.");
  }
});

// ---- Otomatik yakalama ----

function extensionOf(path) {
  var name = baseName(path);
  var i = name.lastIndexOf(".");
  return i > 0 && i < name.length - 1 ? name.substring(i + 1).toLowerCase() : "";
}

function urlPathExtension(url) {
  try {
    return extensionOf(decodeURIComponent(new URL(url).pathname));
  } catch (e) {
    return "";
  }
}

function downloadSize(item) {
  return item.totalBytes > 0 ? item.totalBytes : item.fileSize;
}

function shouldCapture(item, settings) {
  var exts = parseExtensions(settings.extensions);
  if (exts.length === 0) {
    return false;
  }
  var candidates = [urlPathExtension(item.finalUrl || ""), urlPathExtension(item.url || ""), extensionOf(item.filename || "")];
  if (!candidates.some(function (e) { return e !== "" && exts.indexOf(e) >= 0; })) {
    return false;
  }
  var size = downloadSize(item);
  var minBytes = Math.max(0, Number(settings.minSizeMb) || 0) * 1024 * 1024;
  if (size > 0 && size < minBytes) {
    return false;
  }
  return true;
}

extensionApi.downloads.onCreated.addListener(async function (item) {
  try {
    if (item.byExtensionId || item.state !== "in_progress" || !isHttpUrl(item.url)) {
      return;
    }
    var capture = await withRefreshState(async function (until) {
      var settings = await loadSettings();
      if (!until && (!settings.autoCapture || !shouldCapture(item, settings))) {
        return null;
      }
      try {
        await extensionApi.downloads.pause(item.id);
      } catch (e) {
        return null; // duraklatılamadı: modu sonraki indirme için sakla
      }
      if (until) {
        try {
          await extensionApi.storage.session.remove("refreshUntil");
        } catch (e) {
          await extensionApi.downloads.resume(item.id);
          throw e;
        }
      }
      return { refresh: !!until, settings: settings };
    });
    if (!capture) {
      return;
    }
    var result = { ok: false, error: "BoltFetch'e gönderilemedi." };
    try {
      var current = item;
      try {
        var matches = await extensionApi.downloads.search({ id: item.id });
        current = matches[0] || item;
      } catch (e) {
        // İlk indirme kaydındaki bilgileri kullan.
      }
      var size = downloadSize(current);
      result = await sendDownload(item.url, item.referrer, baseName(current.filename || item.filename), capture.settings,
        capture.refresh, size > 0 ? size : downloadSize(item));
    } catch (e) {
      // result varsayılan hata
    }
    if (result.ok) {
      clearError();
      try {
        await extensionApi.downloads.cancel(item.id);
        await extensionApi.downloads.erase({ id: item.id });
      } catch (e) {
        // tarayıcı kaydı temizlenemedi; BoltFetch zaten aldı
      }
    } else {
      showError(result.error);
      try {
        await extensionApi.downloads.resume(item.id);
      } catch (e) {
        // devam ettirilemedi
      }
    }
  } catch (e) {
    showError("Otomatik yakalama başarısız.");
  }
});
