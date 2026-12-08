"use strict";

function classifyMedia(url, contentType) {
  var address;
  try {
    address = new URL(url);
  } catch (e) {
    return null;
  }
  if (!["http:", "https:"].includes(address.protocol) || address.username || address.password) {
    return null;
  }
  var path = address.pathname.toLowerCase();
  if (/\.(ts|m4s)$/.test(path)) { return null; }
  if (path.endsWith(".m3u8")) { return "hls"; }
  if (path.endsWith(".mpd")) { return "dash"; }

  var mime = (contentType || "").split(";", 1)[0].trim().toLowerCase();
  if (["application/vnd.apple.mpegurl", "application/x-mpegurl", "audio/mpegurl"].includes(mime)) {
    return "hls";
  }
  return mime === "application/dash+xml" ? "dash" : null;
}

// YouTube izleme sayfası (yalnız tam eşleşen sunucu adları; BoltFetch Core'daki MediaDetector.IsYouTubeUrl ile aynı kural).
// Geçerliyse sorgu/parça bilgisi atılmış kanonik adresi (oynatma listesi, zaman damgası yok), değilse null döner.
function youtubeVideoUrl(url) {
  var address;
  try {
    address = new URL(url);
  } catch (e) {
    return null;
  }
  if (!["http:", "https:"].includes(address.protocol) || address.username || address.password || address.port) { return null; }
  var host = address.hostname.toLowerCase();
  var segments = address.pathname.split("/").filter(function (part) { return part.length > 0; });
  var id = null;
  var canonical = null;
  if (host === "youtu.be") {
    id = segments.length === 1 ? segments[0] : null;
    canonical = "https://youtu.be/";
  } else if (["youtube.com", "www.youtube.com", "m.youtube.com"].includes(host)) {
    if (segments.length === 1 && segments[0] === "watch") {
      id = address.searchParams.get("v");
      canonical = "https://www.youtube.com/watch?v=";
    } else if (segments.length === 2 && segments[0] === "shorts") {
      id = segments[1];
      canonical = "https://www.youtube.com/shorts/";
    }
  }
  return id && /^[A-Za-z0-9_-]{1,32}$/.test(id) ? canonical + id : null;
}

function mediaPriority(entry) {
  var name = new URL(entry.url).pathname.split("/").pop();
  return entry.kind === "hls" && /(?:^|[-_.])(master|index)(?:$|[-_.])/i.test(name) ? 0 : 1;
}

function compareMedia(left, right) {
  return mediaPriority(left) - mediaPriority(right) || left.firstSeen - right.firstSeen;
}
