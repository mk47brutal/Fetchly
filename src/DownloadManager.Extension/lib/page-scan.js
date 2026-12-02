// These two functions are injected into the page with chrome.scripting.executeScript, so each must be
// completely self-contained (no references to anything outside its own body).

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
