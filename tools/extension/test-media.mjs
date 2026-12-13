import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import vm from "node:vm";

function readScript(name) {
  return readFileSync(new URL(`../../extension/${name}`, import.meta.url), "utf8");
}

const media = vm.createContext({ URL });
vm.runInContext(readScript("media.js"), media);

test("classifies playlist paths and MIME types without picking up segments or query strings", () => {
  const classify = media.classifyMedia;
  assert.equal(classify("https://cdn.example/a/Master.M3U8?token=1#fragment"), "hls");
  assert.equal(classify("http://cdn.example/live.MPD?token=2"), "dash");
  for (const mime of ["application/vnd.apple.mpegurl", "application/x-mpegurl", "audio/mpegurl"]) {
    assert.equal(classify("https://cdn.example/playlist", ` ${mime.toUpperCase()}; charset=utf-8`), "hls");
  }
  assert.equal(classify("https://cdn.example/manifest", "application/dash+xml"), "dash");
  assert.equal(classify("https://cdn.example/part.TS?key=secret", "application/x-mpegurl"), null);
  assert.equal(classify("https://cdn.example/part.m4s", "application/dash+xml"), null);
  assert.equal(classify("https://cdn.example/video.mp4?name=file.m3u8", "video/mp4"), null);
  assert.equal(classify("data:text/plain,manifest.mpd", "application/dash+xml"), null);
  assert.equal(classify("https://user:pass@cdn.example/master.m3u8"), null);
  assert.equal(classify("invalid"), null);
});

function browserFixture() {
  const state = {
    active: { id: 3, url: "https://video.example/watch", title: "  Film: Example?.mp4" },
    granted: false,
    webRequestGranted: false,
    badge: "",
    local: {},
    session: { refreshUntil: 123 },
    sent: [],
    nativeReply: () => ({ ok: true }),
    downloadCalls: []
  };

  function start(firefox, timers = { setTimeout, clearTimeout }) {
    const events = {};
    function event(name) {
      events[name] = [];
      return {
        addListener(listener) { events[name].push(listener); },
        hasListener(listener) { return events[name].includes(listener); },
        removeListener(listener) { events[name] = events[name].filter(item => item !== listener); }
      };
    }
    function storage(data) {
      return {
        async get(keys) {
          if (keys === null) { return structuredClone(data); }
          if (typeof keys === "string") { return { [keys]: structuredClone(data[keys]) }; }
          return Object.fromEntries(Object.entries(keys).map(([key, fallback]) =>
            [key, structuredClone(Object.hasOwn(data, key) ? data[key] : fallback)]));
        },
        async set(values) { Object.assign(data, structuredClone(values)); },
        async remove(keys) { for (const key of [keys].flat()) { delete data[key]; } }
      };
    }
    const webRequest = { onResponseStarted: event("response") };
    const api = {
      action: {
        async getBadgeText() { return state.badge; },
        async setBadgeText({ text }) { state.badge = text; },
        async setBadgeBackgroundColor() {},
        async setTitle() {}
      },
      storage: { local: storage(state.local), session: storage(state.session) },
      permissions: {
        async contains({ permissions }) { return state.granted && (!permissions || state.webRequestGranted); },
        async remove({ origins, permissions }) {
          if (origins) { state.granted = false; }
          if (permissions) { state.webRequestGranted = false; }
          events.permissionRemoved[0]();
          return true;
        },
        onAdded: event("permissionAdded"),
        onRemoved: event("permissionRemoved")
      },
      cookies: { async getAll() { return [{ name: "session", value: "example" }]; } },
      runtime: {
        getURL(path) { return `extension://${path}`; },
        onMessage: event("message"),
        onInstalled: event("installed"),
        onStartup: event("startup"),
        async sendNativeMessage(host, message) {
          assert.equal(host, "com.boltfetch.host");
          state.sent.push(structuredClone(message));
          return state.nativeReply();
        }
      },
      contextMenus: { onClicked: event("menu") },
      downloads: {
        onCreated: event("download"),
        async pause(id) { state.downloadCalls.push(["pause", id]); },
        async search() { return []; },
        async cancel(id) { state.downloadCalls.push(["cancel", id]); },
        async erase({ id }) { state.downloadCalls.push(["erase", id]); return [id]; },
        async resume(id) { state.downloadCalls.push(["resume", id]); }
      },
      tabs: {
        async query() { return [state.active]; },
        onRemoved: event("removed"),
        onUpdated: event("updated"),
        onActivated: event("activated")
      },
      windows: { onFocusChanged: event("focus") },
      get webRequest() { return state.webRequestGranted ? webRequest : undefined; }
    };
    if (!firefox) { api.downloads.onDeterminingFilename = event("filename"); }
    const context = vm.createContext({ URL, ...timers, chrome: api });
    if (firefox) {
      context.browser = api;
      vm.runInContext(["settings.js", "media.js", "background.js"].map(readScript).join("\n"), context);
    } else {
      context.importScripts = (...names) => names.forEach(name => vm.runInContext(readScript(name), context));
      vm.runInContext(readScript("background.js"), context);
    }

    return {
      async emit(name, ...args) { await Promise.all(events[name].map(listener => listener(...args))); },
      async determine(item) {
        const suggestCalls = [];
        assert.equal(events.filename.length, 1);
        assert.equal(events.filename[0](item, (...args) => suggestCalls.push(args)), true);
        await new Promise(resolve => setImmediate(resolve));
        await this.settle();
        return suggestCalls;
      },
      failSettingsRead() { api.storage.local.get = async () => { throw new Error("Storage unavailable"); }; },
      async settle() { await vm.runInContext("mediaStateQueue.then(() => badgeQueue)", context); },
      message(message) {
        return new Promise(resolve => {
          for (const listener of events.message) {
            if (listener(message, { url: "extension://popup.html" }, resolve) === true) { return; }
          }
          assert.fail(`Unhandled popup message ${message.kind}`);
        });
      },
      showError() { vm.runInContext('showError("Test error")', context); }
    };
  }
  return { start, state };
}

const download = {
  id: 1,
  url: "https://files.example/archive.zip",
  filename: "archive.zip",
  referrer: "https://files.example/releases",
  state: "in_progress",
  totalBytes: 1024 * 1024
};

for (const firefox of [false, true]) {
  const browserName = firefox ? "Firefox" : "Chromium";
  test(`${browserName} captures a matching download with default settings`, async () => {
    const { start, state } = browserFixture();
    const background = start(firefox);
    background.showError();
    await background.emit("download", download);
    if (!firefox) {
      assert.deepEqual(state.sent, []);
      assert.deepEqual(await background.determine(download), []);
    }
    assert.deepEqual(state.sent, [{
      v: 1, url: download.url, start: false, size: download.totalBytes, fileName: "archive.zip"
    }]);
    assert.deepEqual(state.downloadCalls, firefox
      ? [["pause", 1], ["cancel", 1], ["erase", 1]]
      : [["cancel", 1], ["erase", 1]]);
    await background.settle();
    assert.equal(state.local.lastError, undefined);
    assert.equal(state.badge, "");
  });

  test(`${browserName} sends start false even with a saved autoStart value`, async () => {
    const { start, state } = browserFixture();
    state.local.autoStart = true;
    state.local.autoCapture = true;
    const background = start(firefox);
    await background.emit("download", download);
    if (!firefox) { assert.deepEqual(await background.determine(download), []); }
    await background.emit("menu", { menuItemId: "boltfetch-download", linkUrl: download.url });
    assert.deepEqual(state.sent.map(message => message.start), [false, false]);
  });
}

test("Chromium suggests once for downloads that do not match capture settings", async () => {
  const { start, state } = browserFixture();
  const background = start(false);
  const dat = { ...download, url: "https://proof.ovh.net/files/1Gb.dat", filename: "1Gb.dat" };
  for (const item of [
    { ...download, url: "https://files.example/note.txt", filename: "note.txt" },
    { ...download, url: "https://files.example/setup.exe", filename: "setup.exe", totalBytes: 500 * 1024 },
    { ...download, totalBytes: -1, fileSize: 500 * 1024 },
    { ...download, byExtensionId: "other-extension" },
    { ...download, url: "blob:https://files.example/123" }
  ]) {
    assert.deepEqual(await background.determine(item), [[]]);
  }
  state.local.extensions = "zip";
  assert.deepEqual(await background.determine(dat), [[]]);
  assert.deepEqual(state.sent, []);
  assert.deepEqual(state.downloadCalls, []);
});

test("Chromium captures 1Gb.dat by default when the size is unknown", async () => {
  const { start, state } = browserFixture();
  const background = start(false);
  const url = "https://proof.ovh.net/files/1Gb.dat";
  assert.deepEqual(await background.determine({ ...download, url, filename: "1Gb.dat", totalBytes: -1, fileSize: -1 }), []);
  assert.deepEqual(state.sent, [{ v: 1, url, start: false, fileName: "1Gb.dat" }]);
  assert.deepEqual(state.downloadCalls, [["cancel", 1], ["erase", 1]]);
});

test("Chromium consumes refresh once and forwards permitted cookie and referer", async () => {
  const { start, state } = browserFixture();
  state.session.refreshUntil = Date.now() + 60_000;
  state.local.autoCapture = false;
  state.local.sendCookies = true;
  state.granted = true;
  const background = start(false);
  assert.deepEqual(await background.determine({ ...download, byExtensionId: "other-extension" }), [[]]);
  assert.deepEqual(await background.determine(download), []);
  assert.deepEqual(await background.determine({ ...download, id: 2 }), [[]]);
  assert.deepEqual(state.sent, [{
    v: 1, url: download.url, start: false, refresh: true, size: download.totalBytes,
    cookie: "session=example", referer: download.referrer, fileName: "archive.zip"
  }]);
  assert.equal(state.session.refreshUntil, undefined);
});

test("Chromium suggests once and reports PDM rejection", async () => {
  const { start, state } = browserFixture();
  state.nativeReply = () => ({ ok: false, error: "Test rejection" });
  const background = start(false);
  assert.deepEqual(await background.determine(download), [[]]);
  assert.equal(state.sent.length, 1);
  assert.deepEqual(state.downloadCalls, []);
  assert.equal(state.local.lastError, "PDM: Test rejection");
  assert.equal(state.badge, "!");
});

test("Chromium suggests once when capture throws", async () => {
  const { start, state } = browserFixture();
  const background = start(false);
  background.failSettingsRead();
  assert.deepEqual(await background.determine(download), [[]]);
  assert.deepEqual(state.sent, []);
  assert.deepEqual(state.downloadCalls, []);
  assert.equal(state.badge, "!");
});

test("Chromium falls back after 10 seconds and ignores a late host reply", async () => {
  const { start, state } = browserFixture();
  let expire;
  let reply;
  state.nativeReply = () => new Promise(resolve => { reply = resolve; });
  const background = start(false, {
    setTimeout(callback, ms) {
      assert.equal(ms, 10_000);
      expire = callback;
    },
    clearTimeout() {}
  });
  const suggestions = await background.determine(download);
  assert.deepEqual(suggestions, []);
  assert.deepEqual(state.downloadCalls, []);
  expire();
  await new Promise(resolve => setImmediate(resolve));
  await background.settle();
  assert.deepEqual(suggestions, [[]]);
  assert.equal(state.badge, "!");
  assert.equal(state.local.lastError, "PDM yanıt vermedi.");
  reply({ ok: true });
  await new Promise(resolve => setImmediate(resolve));
  assert.deepEqual(suggestions, [[]]);
  assert.deepEqual(state.downloadCalls, []);
});

for (const firefox of [false, true]) {
  test(`${firefox ? "Firefox" : "Chromium"} isolates lists, preserves the badge and sends HLS`, async () => {
    const { start, state } = browserFixture();
    let background = start(firefox);
    const master = "https://cdn.example/live/master.m3u8?token=1";
    const dash = "https://cdn.example/dash";
    let timestamp = 0;
    function response(url, tabId = 3, type) {
      background.emit("response", {
        tabId, url, timeStamp: ++timestamp,
        responseHeaders: type ? [{ name: "cOnTeNt-TyPe", value: type }] : []
      });
    }

    state.granted = true;
    response(master);
    await background.settle();
    assert.equal(state.badge, "");
    assert.equal((await background.message({ kind: "mediaStatus" })).enabled, false);
    assert.equal((await background.message({ kind: "setMedia", enabled: true })).enabled, false);
    state.webRequestGranted = true;
    background.emit("permissionAdded");
    await background.message({ kind: "setMedia", enabled: true });
    response(master, -1);
    response(dash, 3, "application/dash+xml");
    for (let i = 0; i < 23; i++) { response(`https://cdn.example/live/${i}.m3u8`); }
    response(master);
    response(master);
    response("https://cdn.example/other/index.m3u8", 4);
    await background.settle();
    assert.equal(state.session["mediaTab:3"].length, 20);
    assert.equal(state.session["mediaTab:3"][0].url, master);
    assert.equal(state.session["mediaTab:3"].filter(entry => entry.url === master).length, 1);
    assert.equal(state.badge, "20");
    assert.equal(state.session["mediaTab:-1"], undefined);

    background = start(firefox);
    assert.equal((await background.message({ kind: "mediaStatus" })).entries.length, 20);
    background.showError();
    state.active = { id: 4, url: "https://video.example/other" };
    background.emit("activated");
    await background.settle();
    assert.equal(state.badge, "!");
    await background.message({ kind: "acknowledgeError" });
    await background.settle();
    assert.equal(state.badge, "1");
    background.emit("removed", 4);
    await background.settle();
    assert.equal(state.session["mediaTab:4"], undefined);

    state.active = { id: 3, url: "https://video.example/watch", title: "  Film: Example?.mp4" };
    assert.equal((await background.message({ kind: "sendMedia", tabId: 4, url: master })).ok, false);
    assert.equal((await background.message({ kind: "sendMedia", tabId: 3, url: dash })).ok, true);
    assert.deepEqual(state.sent[0], {
      v: 1, url: dash, start: false, referer: state.active.url, fileName: "Film Example", media: "dash"
    });
    assert.equal((await background.message({ kind: "sendMedia", tabId: 3, url: master })).ok, true);
    assert.deepEqual(state.sent[1], {
      v: 1, url: master, start: false, referer: state.active.url, fileName: "Film Example", media: "hls"
    });
    state.local.sendCookies = true;
    await background.message({ kind: "sendMedia", tabId: 3, url: master });
    assert.equal(state.sent[2].cookie, "session=example");
    await background.message({ kind: "disableCookies" });
    assert.equal(state.granted, true);

    background.emit("updated", 3, { status: "loading", url: "https://video.example/next" });
    response(master);
    await background.settle();
    assert.equal(state.session["mediaTab:3"].length, 1);
    await background.message({ kind: "setMedia", enabled: false });
    await background.settle();
    assert.equal(state.granted, false);
    assert.equal(state.webRequestGranted, false);
    assert.deepEqual(state.session, { refreshUntil: 123 });
    assert.equal(state.badge, "");

    state.granted = true;
    state.webRequestGranted = true;
    background.emit("permissionAdded");
    await background.message({ kind: "setMedia", enabled: true });
    response(master);
    await background.settle();
    state.local.sendCookies = true;
    state.webRequestGranted = false;
    background.emit("permissionRemoved");
    await background.settle();
    assert.equal(state.local.detectMedia, false);
    assert.equal(state.local.sendCookies, true);
    assert.deepEqual(state.session, { refreshUntil: 123 });
  });
}

test("popup requests permission inside the click and renders HLS and DASH actions", async () => {
  function element() {
    return {
      children: [],
      events: {},
      addEventListener(name, handler) { this.events[name] = handler; },
      append(...children) { this.children.push(...children); },
      replaceChildren() { this.children = []; }
    };
  }
  const elements = new Map();
  const document = {
    createElement: element,
    getElementById(id) {
      if (!elements.has(id)) { elements.set(id, element()); }
      return elements.get(id);
    }
  };
  let inClick = false;
  let grant = false;
  let enabled = false;
  const api = {
    storage: {
      local: { async get() { return {}; } },
      onChanged: { addListener() {} }
    },
    permissions: {
      async contains() { return grant; },
      async request({ origins, permissions }) {
        assert.ok(inClick);
        assert.deepEqual(Array.from(origins), ["http://*/*", "https://*/*"]);
        assert.deepEqual(Array.from(permissions), ["webRequest"]);
        return grant;
      }
    },
    runtime: {
      async sendMessage(message) {
        if (message.kind === "refreshStatus") { return { until: 0 }; }
        if (message.kind === "setMedia") { enabled = message.enabled; }
        return { enabled, tabId: 3, pageTitle: "Test filmi", entries: enabled ? [
          { kind: "hls", url: "https://cdn.example/master.m3u8?token=secret" },
          { kind: "dash", url: "https://cdn.example/playlist.mpd" }
        ] : [] };
      }
    }
  };
  const context = vm.createContext({ chrome: api, document, URL, setTimeout, clearTimeout });
  vm.runInContext(["settings.js", "popup.js"].map(readScript).join("\n"), context);
  await new Promise(resolve => setImmediate(resolve));

  const checkbox = elements.get("detectMedia");
  async function click() {
    checkbox.checked = true;
    inClick = true;
    const pending = checkbox.events.click();
    inClick = false;
    await pending;
  }
  await click();
  assert.equal(checkbox.checked, false);
  assert.equal(elements.get("mediaStatus").textContent, "Site erişimi izni verilmedi.");
  grant = true;
  await click();
  assert.equal(checkbox.checked, true);
  const [hls, dash] = elements.get("mediaList").children;
  assert.equal(hls.children[0].textContent, "HLS · Test filmi");
  assert.equal(hls.children[1].textContent, "cdn.example/master.m3u8");
  assert.equal(hls.children[2].disabled, false);
  assert.equal(dash.children[0].textContent, "DASH · Test filmi");
  assert.equal(dash.children[2].disabled, false);
  assert.equal(dash.children.length, 3);
});

test("classifies YouTube watch pages by exact host and canonicalizes the address", () => {
  const youtube = media.youtubeVideoUrl;
  assert.equal(youtube("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1&t=42s"), "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
  assert.equal(youtube("https://m.youtube.com/watch?feature=share&v=abc_DEF-123"), "https://www.youtube.com/watch?v=abc_DEF-123");
  assert.equal(youtube("https://youtube.com/shorts/abc123?si=x"), "https://www.youtube.com/shorts/abc123");
  assert.equal(youtube("https://youtu.be/abc123?t=5"), "https://youtu.be/abc123");
  for (const rejected of [
    "https://www.youtube.com/", "https://www.youtube.com/playlist?list=PL1", "https://www.youtube.com/channel/abc", "https://www.youtube.com/watch",
    "https://www.youtube.com/watch?v=", "https://www.youtube.com/watch?v=a%20b", "https://youtu.be/", "https://youtu.be/a/b",
    "https://youtube.com.evil.test/watch?v=abc", "https://notyoutube.com/watch?v=abc", "https://evilyoutu.be/abc", "https://music.youtube.com/watch?v=abc",
    "https://user:pass@www.youtube.com/watch?v=abc", "https://www.youtube.com:8443/watch?v=abc", "ftp://www.youtube.com/watch?v=abc", "invalid"
  ]) {
    assert.equal(youtube(rejected), null, rejected);
  }
});

for (const firefox of [false, true]) {
  test(`${firefox ? "Firefox" : "Chromium"} sends the active YouTube tab without cookies or referer`, async () => {
    const { start, state } = browserFixture();
    const background = start(firefox);
    state.local.sendCookies = true;
    state.granted = true;

    state.active = { id: 9, url: "https://www.youtube.com/watch?v=abc123&list=PL1", title: "Video - YouTube" };
    assert.equal((await background.message({ kind: "youtubeStatus" })).available, true);
    assert.equal((await background.message({ kind: "sendYouTube" })).ok, true);
    assert.deepEqual(state.sent, [{ v: 1, url: "https://www.youtube.com/watch?v=abc123", start: false, media: "youtube" }]);

    state.active = { id: 9, url: "https://video.example/watch?v=abc123", title: "Başka site" };
    assert.equal((await background.message({ kind: "youtubeStatus" })).available, false);
    assert.equal((await background.message({ kind: "sendYouTube" })).ok, false);
    assert.equal(state.sent.length, 1);
  });
}
