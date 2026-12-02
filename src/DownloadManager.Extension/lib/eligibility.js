// Pure functions deciding whether a browser download should be handed to Fetchly.
// No chrome.* access here so they can be unit-tested with Node.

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

/**
 * Decide what to do with a chrome.downloads DownloadItem.
 * Returns { intercept: boolean, reason: string, url?: string }.
 */
export function evaluateDownload(item, settings) {
  if (!settings.enabled) return { intercept: false, reason: 'integration-disabled' };
  if (!settings.interceptDownloads) return { intercept: false, reason: 'interception-off' };
  if (item.byExtensionId) return { intercept: false, reason: 'started-by-extension' }; // includes our own fallback
  if (item.state && item.state !== 'in_progress') return { intercept: false, reason: 'not-in-progress' };

  const url = item.finalUrl || item.url;
  if (!isHttpUrl(url)) return { intercept: false, reason: 'unsupported-scheme' };

  // An excluded site can be the file host, the original link, or the page that started the download.
  for (const candidate of [item.url, item.finalUrl, item.referrer]) {
    if (candidate && isExcluded(candidate, settings.excludedSites)) {
      return { intercept: false, reason: 'excluded-site' };
    }
  }

  // A web page is not a file: leave it to the browser (the link is probably a landing/login page).
  const mime = String(item.mime || '').toLowerCase();
  if (mime.startsWith('text/html') || mime.startsWith('application/xhtml')) {
    return { intercept: false, reason: 'web-page' };
  }

  const minBytes = settings.minSizeMB * 1024 * 1024;
  if (minBytes > 0 && item.fileSize > 0 && item.fileSize < minBytes) {
    return { intercept: false, reason: 'too-small' };
  }
  return {
    intercept: true,
    reason: 'eligible',
    url,
    referrer: isHttpUrl(item.referrer) ? item.referrer : undefined,
    fileName: browserFileName(item.filename),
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
