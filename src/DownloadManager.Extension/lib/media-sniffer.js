// Pure helpers for recognising downloadable media in network responses. No chrome.* access (unit-tested with Node).

const MEDIA_EXT = /\.(mp4|m4v|webm|mkv|mov|avi|flv|wmv|mp3|m4a|aac|ogg|opus|wav|flac)(\?|#|$)/i;
const AUDIO_EXT = /\.(mp3|m4a|aac|ogg|opus|wav|flac)(\?|#|$)/i;
const STREAM_MIME = /^(application\/(vnd\.apple\.mpegurl|x-mpegurl|dash\+xml)|audio\/(x-mpegurl|mpegurl))/i;
const STREAM_EXT = /\.(m3u8|mpd)(\?|#|$)/i;

/** Ignore tiny responses (ads, pings, preview chunks). Unknown sizes are kept. */
export const MIN_MEDIA_BYTES = 200 * 1024;
export const MAX_CAPTURES = 30;

function headerValue(headers, name) {
  const h = (headers ?? []).find((x) => x.name.toLowerCase() === name);
  return h?.value ?? '';
}

/** Total size of the file, from Content-Range ("bytes 0-1/12345") when present, else Content-Length. */
export function totalSize(headers) {
  const range = /\/(\d+)\s*$/.exec(headerValue(headers, 'content-range'));
  if (range) return Number(range[1]);
  const len = Number(headerValue(headers, 'content-length'));
  return Number.isFinite(len) && len > 0 ? len : -1;
}

/**
 * Classifies a completed response.
 * Returns null (ignore), { kind: 'stream' } (HLS/DASH playlist, cannot be saved as one file),
 * or { kind: 'video' | 'audio', url, size, mime }.
 */
export function classifyResponse({ url, statusCode, responseHeaders }) {
  if (statusCode !== 200 && statusCode !== 206) return null;
  let parsed;
  try { parsed = new URL(url); } catch { return null; }
  if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') return null;
  // YouTube's media servers hand out signed, partial chunks: use the YouTube download instead.
  if (/(^|\.)googlevideo\.com$/i.test(parsed.hostname)) return null;

  const mime = headerValue(responseHeaders, 'content-type').split(';')[0].trim().toLowerCase();
  if (STREAM_MIME.test(mime) || STREAM_EXT.test(parsed.pathname)) return { kind: 'stream' };

  const byMime = mime.startsWith('video/') || mime.startsWith('audio/');
  const generic = mime === '' || mime === 'application/octet-stream' || mime === 'binary/octet-stream';
  const byExt = generic && MEDIA_EXT.test(parsed.pathname);
  if (!byMime && !byExt) return null;

  // Streaming segments (.ts / .m4s) are not whole files.
  if (/\.(ts|m4s)$/i.test(parsed.pathname)) return null;

  const size = totalSize(responseHeaders);
  if (size >= 0 && size < MIN_MEDIA_BYTES) return null;

  const isAudio = mime.startsWith('audio/') || (!byMime && AUDIO_EXT.test(parsed.pathname));
  return { kind: isAudio ? 'audio' : 'video', url: parsed.href, size, mime };
}

/** URL without its query/fragment: the same file served with different range or token parameters counts once. */
function identity(url) {
  try { const u = new URL(url); return u.origin + u.pathname; } catch { return url; }
}

/** Returns a new state { items, streams } with the capture added (newest first, de-duplicated, capped). */
export function addCapture(state, capture, max = MAX_CAPTURES) {
  const items = [...(state?.items ?? [])];
  let streams = state?.streams ?? 0;
  if (capture.kind === 'stream') return { items, streams: streams + 1 };

  const key = identity(capture.url);
  const at = items.findIndex((c) => identity(c.url) === key);
  if (at >= 0) {
    const old = items[at];
    items.splice(at, 1);
    capture = { ...capture, size: capture.size >= 0 ? capture.size : old.size };
  }
  items.unshift(capture);
  return { items: items.slice(0, max), streams };
}

/** The capture most likely to be "the video being watched": biggest known size, else the newest. */
export function pickBest(items, kind = 'video') {
  const list = (items ?? []).filter((c) => c.kind === kind);
  if (list.length === 0) return undefined;
  return [...list].sort((a, b) => (b.size ?? -1) - (a.size ?? -1))[0] ?? list[0];
}

export function fileNameFromUrl(url) {
  try {
    const last = decodeURIComponent(new URL(url).pathname.split('/').filter(Boolean).pop() ?? '');
    return last || new URL(url).hostname;
  } catch { return url; }
}
