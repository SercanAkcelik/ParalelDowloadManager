// BoltFetch MV3 arka plan betiği. Cookie/referer/URL değerleri loglanmaz.
"use strict";

if (typeof importScripts === "function") {
  importScripts("settings.js", "media.js");
}

var MENU_ID = "boltfetch-download";
var SEND_TIMEOUT_MS = 20000;
// Chromium dosya adı kararını 15 saniye bekler.
var FILENAME_SEND_TIMEOUT_MS = 10000;
var MAX_COOKIE_LENGTH = 32 * 1024;
var MAX_REFERER_LENGTH = 8 * 1024;
var MAX_URL_LENGTH = 8 * 1024;
var MAX_FILENAME_LENGTH = 255;
var MAX_MEDIA_PER_TAB = 20;
var refreshStateQueue = Promise.resolve();
var mediaStateQueue = Promise.resolve();
var badgeQueue = Promise.resolve();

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
  updateBadge(message);
  extensionApi.storage.local.set({ lastError: message });
}

function clearError() {
  updateBadge(null);
  extensionApi.storage.local.remove("lastError");
}

// undefined yalnız sayıyı günceller, null hata rozetini kaldırır.
function updateBadge(error) {
  badgeQueue = badgeQueue.then(async function () {
    var action = extensionApi.action;
    if (error) {
      await action.setBadgeBackgroundColor({ color: "#C62828" });
      await action.setBadgeText({ text: "!" });
      await action.setTitle({ title: "PDM: " + error });
      return;
    }
    if (error === undefined && await action.getBadgeText({}) === "!") { return; }
    var tab = await activeMediaTab();
    var count = tab ? (await readTabMedia(tab.id)).length : 0;
    if (error === null) { await action.setTitle({ title: "PDM" }); }
    await action.setBadgeBackgroundColor({ color: "#245B9E" });
    await action.setBadgeText({ text: count ? String(count) : "" });
  }).catch(function () {});
}

function describeError(err) {
  var raw = err && err.message ? String(err.message) : "";
  if (/not found|no such native application/i.test(raw)) {
    return "PDM ana bilgisayar uygulaması bulunamadı. PDM'de Ayarlar > Tarayıcı entegrasyonu > Kaydet'i kullanın.";
  }
  if (/forbidden|not allowed/i.test(raw)) {
    return "PDM bu uzantıya izin vermiyor (uzantı kimliği eşleşmiyor).";
  }
  if (raw === "timeout") {
    return "PDM yanıt vermedi.";
  }
  return "PDM'ye ulaşılamadı.";
}

// Yanıt biçimi: { ok, error? }. Dönüş: { ok:true } ya da { ok:false, error:"genel mesaj" }.
function sendToHost(message, timeoutMs = SEND_TIMEOUT_MS) {
  var timer;
  var timeout = new Promise(function (resolve) {
    timer = setTimeout(function () { resolve({ ok: false, error: "PDM yanıt vermedi." }); }, timeoutMs);
  });
  var call = new Promise(function (resolve) {
    try {
      extensionApi.runtime.sendNativeMessage(BOLTFETCH_HOST, message).then(function (resp) {
        if (resp && resp.ok === true) {
          resolve({ ok: true });
        } else {
          resolve({ ok: false, error: resp && typeof resp.error === "string" && resp.error ? "PDM: " + resp.error : "PDM isteği kabul etmedi." });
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

async function sendDownload(url, referer, fileName, settings, refresh, size, includeReferer, media, timeoutMs) {
  var msg = { v: 1, url: url, start: false };
  if (refresh) {
    msg.refresh = true;
  }
  if (Number.isSafeInteger(size) && size > 0) { msg.size = size; }
  // YouTube indirmesi yt-dlp ile yapılır ve tarayıcı oturumunu kullanmaz: cookie ve referer hiçbir koşulda gönderilmez.
  var creds = media === "youtube" ? {} : await buildCredentials(settings, url, referer);
  if (creds.cookie) { msg.cookie = creds.cookie; }
  if (media !== "youtube" && (creds.referer || (includeReferer && isHttpUrl(referer) && referer.length <= MAX_REFERER_LENGTH))) {
    msg.referer = referer;
  }
  if (fileName && isValidFileName(fileName)) { msg.fileName = fileName.trim(); }
  if (media === "hls" || media === "dash" || media === "youtube") { msg.media = media; }
  return sendToHost(msg, timeoutMs);
}

// ---- Sayfadaki videolar ----

function withMediaState(action) {
  var result = mediaStateQueue.then(action);
  mediaStateQueue = result.catch(function () {});
  return result;
}

async function activeMediaTab() {
  var tabs = await extensionApi.tabs.query({ active: true, lastFocusedWindow: true });
  return tabs[0];
}

async function readTabMedia(tabId) {
  var key = MEDIA_TAB_PREFIX + tabId;
  var stored = await extensionApi.storage.session.get(key);
  return stored[key] || [];
}

async function mediaEnabled() {
  var settings = await extensionApi.storage.local.get("detectMedia");
  return settings.detectMedia === true && await extensionApi.permissions.contains(MEDIA_PERMISSIONS);
}

async function clearMediaRecords() {
  var stored = await extensionApi.storage.session.get(null);
  var keys = Object.keys(stored).filter(function (key) { return key.startsWith(MEDIA_TAB_PREFIX); });
  if (keys.length) { await extensionApi.storage.session.remove(keys); }
  updateBadge();
}

function clearTabMedia(tabId) {
  withMediaState(async function () {
    var key = MEDIA_TAB_PREFIX + tabId;
    var stored = await extensionApi.storage.session.get(key);
    if (stored[key]) {
      await extensionApi.storage.session.remove(key);
      updateBadge();
    }
  });
}

function collectMedia(details) {
  if (details.tabId < 0 || !isHttpUrl(details.url)) { return; }
  var header = (details.responseHeaders || []).find(function (entry) {
    return entry.name.toLowerCase() === "content-type";
  });
  var kind = classifyMedia(details.url, header?.value);
  if (!kind) { return; }

  withMediaState(async function () {
    if (!(await mediaEnabled())) { return; }
    var entries = await readTabMedia(details.tabId);
    if (entries.some(function (entry) { return entry.url === details.url; })) { return; }
    var candidate = { url: details.url, kind: kind, firstSeen: details.timeStamp };
    if (entries.length === MAX_MEDIA_PER_TAB && compareMedia(candidate, entries[entries.length - 1]) >= 0) {
      return;
    }
    entries.push(candidate);
    entries.sort(compareMedia);
    await extensionApi.storage.session.set({
      [MEDIA_TAB_PREFIX + details.tabId]: entries.slice(0, MAX_MEDIA_PER_TAB)
    });
    updateBadge();
  });
}

function registerMediaListener() {
  var responses = extensionApi.webRequest?.onResponseStarted;
  if (responses && !responses.hasListener(collectMedia)) {
    responses.addListener(collectMedia, { urls: ALL_SITES.origins }, ["responseHeaders"]);
  }
}

// Kayıtlı izinle arka plan uyandığında dinleyiciyi eşzamanlı kur.
registerMediaListener();
extensionApi.permissions.onAdded.addListener(registerMediaListener);

extensionApi.tabs.onRemoved.addListener(clearTabMedia);
extensionApi.tabs.onUpdated.addListener(function (tabId, change) {
  if (change.status === "loading" || change.url !== undefined) { clearTabMedia(tabId); }
});
extensionApi.tabs.onActivated.addListener(function () { updateBadge(); });
extensionApi.windows.onFocusChanged.addListener(function () { updateBadge(); });
extensionApi.permissions.onRemoved.addListener(function () {
  withMediaState(async function () {
    if (!(await extensionApi.permissions.contains(ALL_SITES))) {
      await extensionApi.storage.local.set({ detectMedia: false, sendCookies: false });
    } else if (!(await extensionApi.permissions.contains(MEDIA_PERMISSIONS))) {
      await extensionApi.storage.local.set({ detectMedia: false });
    } else {
      return;
    }
    await clearMediaRecords();
  });
});

function mediaFileName(title, url) {
  var pathName = baseName(new URL(url).pathname);
  try { pathName = decodeURIComponent(pathName); } catch (e) { /* kodlanmış adı kullan */ }
  return (title || pathName)
    .trim().replace(/\.(m3u8|mpd|mp4|webm|mkv|mov|ts)$/i, "")
    .replace(/[.\x00-\x1F\x7F-\x9F:<>|?*"\/\\]/g, " ").replace(/\s+/g, " ")
    .slice(0, MAX_FILENAME_LENGTH).trim() || "video";
}

// Etkin sekme bir YouTube izleme sayfasıysa popup "Bu videoyu indir" düğmesini gösterir. Yalnız activeTab izni gerekir (site/webRequest izni
// ve video algılama kapalı olabilir). Adres popup'tan alınmaz: arka plan etkin sekmeyi kendisi okur ve kanonik adresi kendisi üretir.
async function handleYouTube(kind) {
  var tab = await activeMediaTab();
  var url = tab && youtubeVideoUrl(tab.url);
  if (kind === "youtubeStatus") { return { available: !!url }; }
  if (!url) { return { ok: false, error: "Etkin sekme bir YouTube video sayfası değil." }; }
  var settings = await loadSettings();
  var sent = await sendDownload(url, undefined, null, settings, false, undefined, false, "youtube");
  if (sent.ok) { clearError(); } else { showError(sent.error); }
  return sent;
}

extensionApi.runtime.onMessage.addListener(function (message, sender, respond) {
  if (sender.url !== extensionApi.runtime.getURL("popup.html")
      || !["mediaStatus", "setMedia", "sendMedia", "disableCookies", "acknowledgeError", "youtubeStatus", "sendYouTube"].includes(message?.kind)) {
    return;
  }

  if (message.kind === "youtubeStatus" || message.kind === "sendYouTube") {
    handleYouTube(message.kind).then(respond, function () { respond({ error: "PDM işlemi tamamlayamadı." }); });
    return true;
  }

  withMediaState(async function () {
    if (message.kind === "acknowledgeError") {
      updateBadge(null);
      return { ok: true };
    }
    if (message.kind === "disableCookies") {
      await extensionApi.storage.local.set({ sendCookies: false });
      if (!(await mediaEnabled())) { await extensionApi.permissions.remove(ALL_SITES); }
      return { ok: true };
    }
    if (message.kind === "setMedia") {
      if (message.enabled === true) {
        var granted = await extensionApi.permissions.contains(MEDIA_PERMISSIONS);
        if (granted) { registerMediaListener(); }
        await extensionApi.storage.local.set({ detectMedia: granted });
      } else {
        await extensionApi.storage.local.set({ detectMedia: false, sendCookies: false });
        await clearMediaRecords();
        extensionApi.webRequest?.onResponseStarted.removeListener(collectMedia);
        await extensionApi.permissions.remove(MEDIA_PERMISSIONS);
      }
    }
    var enabled = await mediaEnabled();
    var tab = enabled ? await activeMediaTab() : undefined;
    var entries = tab ? await readTabMedia(tab.id) : [];
    if (message.kind === "sendMedia") {
      var entry = tab?.id === message.tabId && entries.find(function (item) {
        return (item.kind === "hls" || item.kind === "dash") && item.url === message.url;
      });
      return entry ? { entry: entry, referer: tab.url, title: tab.title }
        : { ok: false, error: "Bu video artık etkin sekmenin listesinde yok." };
    }
    return { enabled: enabled, tabId: tab?.id, pageTitle: tab?.title, entries: entries };
  }).then(async function (result) {
    if (message.kind !== "sendMedia" || !result.entry) { return result; }
    // Native yanıtını beklerken gezinme ve izin değişiklikleri işlenebilir.
    var entry = result.entry;
    var settings = await loadSettings();
    var sent = await sendDownload(entry.url, result.referer, mediaFileName(result.title, entry.url),
      settings, false, undefined, true, entry.kind);
    if (sent.ok) { clearError(); } else { showError(sent.error); }
    return sent;
  }).then(respond, function () { respond({ error: "PDM işlemi tamamlayamadı." }); });
  return true;
});

// ---- Bağlam menüsü ----

function createMenu() {
  // Geri çağırmalı removeAll, Chrome 110'da da çalışır.
  chrome.contextMenus.removeAll(function () {
    extensionApi.contextMenus.create({
      id: MENU_ID,
      title: "PDM ile indir",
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
    showError("PDM'ye gönderilemedi.");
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

async function captureBeforeFilename(item, suggest) {
  var cancelled = false;
  try {
    if (item.byExtensionId || item.state !== "in_progress" || !isHttpUrl(item.url)) {
      return;
    }
    var capture = await withRefreshState(async function (until) {
      var settings = await loadSettings();
      if (!until && (!settings.autoCapture || !shouldCapture(item, settings))) {
        return null;
      }
      if (until) {
        await extensionApi.storage.session.remove("refreshUntil");
      }
      return { refresh: !!until, settings: settings };
    });
    if (!capture) {
      return;
    }
    var result = await sendDownload(item.url, item.referrer, baseName(item.filename), capture.settings,
      capture.refresh, downloadSize(item), false, undefined, FILENAME_SEND_TIMEOUT_MS);
    if (!result.ok) {
      showError(result.error);
      return;
    }
    await extensionApi.downloads.cancel(item.id);
    cancelled = true;
    clearError();
    try {
      await extensionApi.downloads.erase({ id: item.id });
    } catch (e) {
      // İndirme iptal edildi; geçmiş kaydı temizlenemedi.
    }
  } catch (e) {
    showError("Otomatik yakalama başarısız.");
  } finally {
    if (!cancelled) { suggest(); }
  }
}

async function captureAfterCreated(item) {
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
    var result = { ok: false, error: "PDM'ye gönderilemedi." };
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
}

if (extensionApi.downloads.onDeterminingFilename) {
  extensionApi.downloads.onDeterminingFilename.addListener(function (item, suggest) {
    void captureBeforeFilename(item, suggest);
    return true;
  });
} else {
  extensionApi.downloads.onCreated.addListener(captureAfterCreated);
}
