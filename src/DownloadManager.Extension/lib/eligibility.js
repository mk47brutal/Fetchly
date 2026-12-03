// Pure functions deciding whether a browser download should be handed to Fetchly.
// No chrome.* access here so they can be unit-tested with Node.
//
// The detector intentionally scores evidence instead of rejecting a download solely because
// the first response looks like HTML. Modern sites commonly redirect through landing pages,
// signed URLs, or download endpoints before the browser knows the final file type.

export function isHttpUrl(value) {
  try {
    const u = new URL(value);
    return u.protocol === 'http:' || u.protocol === 'https:';
  } catch {
    return false;
  }
}

/** Accepts "example.com", "*.example.com", or a full URL; returns a lowercase host or null. */
export function normalizeSite(entry) {
  if (typeof entry !== 'string') return null;
  let text = entry.trim().toLowerCase();
  if (!text) return null;
  if (text.startsWith('*.')) text = text.slice(2);
  try {
    const host = text.includes('://') ? new URL(text).hostname : new URL('https://' + text).hostname;
    return /^[a-z0-9.-]+$/.test(host) && host.includes('.') || host === 'localhost' ? host : null;
  } catch {
    return null;
  }
}

/** True if the URL's host equals an excluded host or is a subdomain of it. */
export function isExcluded(url, excludedSites) {
  let host;
  try { host = new URL(url).hostname.toLowerCase(); } catch { return false; }
  return (excludedSites ?? []).some((site) => host === site || host.endsWith('.' + site));
}

const DOWNLOAD_EXT = new Set([
  '7z', 'apk', 'arj', 'avi', 'bin', 'bz2', 'cab', 'csv', 'deb', 'dmg', 'doc', 'docx',
  'epub', 'exe', 'flac', 'gif', 'gz', 'iso', 'jar', 'jpeg', 'jpg', 'm4a', 'm4v', 'mkv',
  'mov', 'mp3', 'mp4', 'msi', 'ods', 'odt', 'ogg', 'pdf', 'pkg', 'png', 'ppt', 'pptx',
  'rar', 'rpm', 'rtf', 'tar', 'tgz', 'torrent', 'txt', 'wav', 'webm', 'webp', 'wma',
  'wmv', 'xls', 'xlsx', 'xml', 'xz', 'zip', 'zst',
]);

const WEB_EXT = new Set(['html', 'htm', 'php', 'asp', 'aspx', 'jsp', 'cfm']);

function urlPathExtension(value) {
  try {
    const path = new URL(value).pathname;
    const m = /\.([a-z0-9]{1,12})$/i.exec(path);
    return m?.[1]?.toLowerCase() ?? '';
  } catch {
    return '';
  }
}

function urlLooksLikeDownload(value) {
  try {
    const u = new URL(value);
    const text = (u.pathname + u.search).toLowerCase();
    return /(?:^|[/?=&_-])(download|downloads|attachment|attachments|export|file|fetch|serve|blob|document)(?:[/?=&_.-]|$)/i.test(text)
      || /(?:^|[?&])(download|attachment|raw|export)=?(?:1|true|yes)?(?:&|$)/i.test(u.search);
  } catch {
    return false;
  }
}

function headerValue(headers, name) {
  const target = name.toLowerCase();
  return (headers ?? []).find((h) => String(h?.name ?? '').toLowerCase() === target)?.value ?? '';
}

export function parseContentDisposition(value) {
  if (typeof value !== 'string' || !value) return {};
  const star = /(?:^|;)\s*filename\*=\s*(?:UTF-8''|)([^;]+)/i.exec(value);
  const plain = /(?:^|;)\s*filename\s*=\s*(?:"([^"]+)"|([^;]+))/i.exec(value);
  const raw = star?.[1] ?? plain?.[1] ?? plain?.[2];
  if (!raw) return {};
  try {
    const decoded = decodeURIComponent(raw.trim());
    return { attachment: /attachment/i.test(value), fileName: browserFileName(decoded) };
  } catch {
    return { attachment: /attachment/i.test(value), fileName: browserFileName(raw.trim()) };
  }
}

function responseHintScore(hint) {
  if (!hint) return 0;
  let score = 0;
  const mime = String(hint.mime ?? '').split(';')[0].trim().toLowerCase();
  if (hint.attachment) score += 55;
  if (mime && mime !== 'text/html' && mime !== 'application/xhtml+xml') score += 18;
  if (mime === 'application/octet-stream' || mime === 'binary/octet-stream') score += 12;
  const length = Number(hint.size);
  if (Number.isFinite(length) && length > 0) score += length >= 1024 * 1024 ? 12 : 5;
  return score;
}

/**
 * Score the evidence that a browser download is a real file transfer.
 * 0-29 = probably navigation; 30+ = eligible; 55+ = strong.
 */
export function scoreDownload(item, responseHint = undefined) {
  const url = item?.finalUrl || item?.url || '';
  const original = item?.url || '';
  const mime = String(item?.mime || responseHint?.mime || '').split(';')[0].trim().toLowerCase();
  const fileName = browserFileName(item?.filename) || responseHint?.fileName;
  const ext = urlPathExtension(fileName || url);
  let score = 0;
  const reasons = [];

  if (mime.startsWith('text/html') || mime.startsWith('application/xhtml')) {
    score -= 35;
    reasons.push('html-response');
  } else if (mime.startsWith('video/') || mime.startsWith('audio/') || mime === 'application/pdf') {
    score += 28;
    reasons.push('known-mime');
  } else if (mime === 'application/octet-stream' || mime === 'binary/octet-stream') {
    score += 20;
    reasons.push('binary-mime');
  } else if (mime) {
    score += 10;
    reasons.push('non-html-mime');
  }

  if (DOWNLOAD_EXT.has(ext)) {
    score += 35;
    reasons.push('file-extension');
  } else if (WEB_EXT.has(ext)) {
    score -= 25;
    reasons.push('web-extension');
  }

  if (urlLooksLikeDownload(url) || urlLooksLikeDownload(original)) {
    score += 22;
    reasons.push('download-url');
  }

  if (responseHintScore(responseHint) > 0) {
    score += responseHintScore(responseHint);
    reasons.push('response-headers');
  }

  if (Number(item?.fileSize) > 0) {
    score += Number(item.fileSize) >= 1024 * 1024 ? 12 : 5;
    reasons.push('known-size');
  }

  if (original && url && original !== url) {
    score += 8;
    reasons.push('redirected');
  }

  if (fileName) {
    score += 8;
    reasons.push('filename');
  }

  return { score, reasons, fileName };
}

/**
 * Decide what to do with a chrome.downloads DownloadItem.
 * Returns { intercept: boolean, reason, score, url, referrer, fileName }.
 */
export function evaluateDownload(item, settings, responseHint = undefined) {
  if (!settings.enabled) return { intercept: false, reason: 'integration-disabled' };
  if (!settings.interceptDownloads) return { intercept: false, reason: 'interception-off' };
  if (item.byExtensionId) return { intercept: false, reason: 'started-by-extension' };
  if (item.state && item.state !== 'in_progress') return { intercept: false, reason: 'not-in-progress' };

  const url = item.finalUrl || item.url;
  if (!isHttpUrl(url)) return { intercept: false, reason: 'unsupported-scheme' };

  for (const candidate of [item.url, item.finalUrl, item.referrer]) {
    if (candidate && isExcluded(candidate, settings.excludedSites)) {
      return { intercept: false, reason: 'excluded-site' };
    }
  }

  const disposition = parseContentDisposition(responseHint?.contentDisposition);
  const hint = responseHint ? { ...responseHint, ...disposition } : disposition.fileName ? disposition : undefined;
  const scored = scoreDownload(item, hint);
  const minBytes = settings.minSizeMB * 1024 * 1024;

  if (minBytes > 0 && item.fileSize > 0 && item.fileSize < minBytes) {
    return { intercept: false, reason: 'too-small', score: scored.score };
  }

  // Strong server evidence (attachment) can override an otherwise HTML-looking landing response.
  // Otherwise require multiple independent signals before taking over a navigation.
  const threshold = hint?.attachment ? 30 : 30;
  if (scored.score < threshold) {
    return { intercept: false, reason: 'low-confidence', score: scored.score, signals: scored.reasons };
  }

  return {
    intercept: true,
    reason: scored.score >= 55 ? 'high-confidence' : 'eligible',
    score: scored.score,
    signals: scored.reasons,
    url,
    referrer: isHttpUrl(item.referrer) ? item.referrer : undefined,
    fileName: scored.fileName,
  };
}

/** Base name of the path the browser chose, or undefined when it has not picked one yet. */
export function browserFileName(path) {
  if (typeof path !== 'string' || !path) return undefined;
  const name = path.split(/[\\/]/).pop();
  return name && name.length <= 255 ? name : undefined;
}

export function uniqueHttpUrls(urls, max = 50) {
  const seen = new Set();
  for (const u of urls ?? []) {
    if (isHttpUrl(u)) seen.add(new URL(u).href);
    if (seen.size >= max) break;
  }
  return [...seen];
}

export function isStreamingManifest(url) {
  return /\.(m3u8|mpd)(\?|#|$)/i.test(url);
}
