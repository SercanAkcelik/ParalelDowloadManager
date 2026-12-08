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

function mediaPriority(entry) {
  var name = new URL(entry.url).pathname.split("/").pop();
  return entry.kind === "hls" && /(?:^|[-_.])(master|index)(?:$|[-_.])/i.test(name) ? 0 : 1;
}

function compareMedia(left, right) {
  return mediaPriority(left) - mediaPriority(right) || left.firstSeen - right.firstSeen;
}
