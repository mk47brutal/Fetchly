// Page scanners injected with chrome.scripting.executeScript.
// Each exported function is self-contained because it executes inside the target page.

export function collectMediaOnPage() {
  const result = { urls: [], blobCount: 0, manifestCount: 0, drm: false };
  const seen = new Set();
  const add = (raw) => {
    if (!raw) return;
    try {
      const u = new URL(raw, document.baseURI);
      if (u.protocol === 'blob:') { result.blobCount++; return; }
      if (u.protocol !== 'http:' && u.protocol !== 'https:') return;
      if (/\.(m3u8|mpd)(\?|#|$)/i.test(u.href)) { result.manifestCount++; return; }
      if (!seen.has(u.href)) { seen.add(u.href); result.urls.push(u.href); }
    } catch { /* ignore malformed URLs */ }
  };
  for (const el of document.querySelectorAll('video, audio')) {
    if (el.mediaKeys) result.drm = true;
    add(el.currentSrc || el.src);
    for (const s of el.querySelectorAll('source[src]')) add(s.src);
  }
  return result;
}

export function collectSelectedLinks() {
  const urls = [];
  const selection = window.getSelection();
  if (!selection || selection.rangeCount === 0) return urls;
  const range = selection.getRangeAt(0);
  const seen = new Set();
  for (const a of document.querySelectorAll('a[href]')) {
    if (!range.intersectsNode(a)) continue;
    try {
      const u = new URL(a.href, document.baseURI);
      if ((u.protocol === 'http:' || u.protocol === 'https:') && !seen.has(u.href)) {
        seen.add(u.href);
        urls.push(u.href);
      }
    } catch { /* ignore */ }
    if (urls.length >= 50) break;
  }
  return urls;
}

/**
 * Finds links that look like actual files/download endpoints without sending every
 * navigation link on a page. This is deliberately heuristic: the native downloader
 * still performs the authoritative request later.
 */
export function collectDownloadLinksOnPage() {
  const urls = [];
  const seen = new Set();
  const fileExt = /\.(7z|apk|avi|bin|bz2|cab|csv|deb|dmg|docx?|epub|exe|flac|gif|gz|iso|jar|jpeg|jpg|m4a|m4v|mkv|mov|mp3|mp4|msi|ods|odt|ogg|pdf|pkg|png|pptx?|rar|rpm|tar|tgz|torrent|txt|wav|webm|webp|xls[xm]?|zip|zst)(?:[?#]|$)/i;
  const endpoint = /(?:^|[/?=&_-])(download|downloads|attachment|attachments|export|raw|file|fetch|serve)(?:[/?=&_.-]|$)/i;
  const add = (raw, score) => {
    if (!raw || score < 2) return;
    try {
      const u = new URL(raw, document.baseURI);
      if (!/^https?:$/.test(u.protocol) || seen.has(u.href)) return;
      seen.add(u.href);
      urls.push(u.href);
    } catch { /* ignore */ }
  };

  for (const a of document.querySelectorAll('a[href], area[href]')) {
    const href = a.href;
    if (!href) continue;
    let score = 0;
    if (a.hasAttribute('download')) score += 4;
    if (fileExt.test(href)) score += 3;
    if (endpoint.test(new URL(href, document.baseURI).pathname + new URL(href, document.baseURI).search)) score += 2;
    const text = (a.textContent || a.getAttribute('aria-label') || a.title || '').trim();
    if (/\b(download|save|export|attachment|direct)\b/i.test(text)) score += 2;
    add(href, score);
    if (urls.length >= 100) break;
  }

  return urls;
}
