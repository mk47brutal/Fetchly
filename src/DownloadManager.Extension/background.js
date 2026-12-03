// Fetchly integration - MV3 service worker.
// Event listeners must be registered synchronously at the top level so the worker can be woken by them.
import { loadSettings } from './lib/settings.js';
import { evaluateDownload, uniqueHttpUrls, isStreamingManifest, isHttpUrl } from './lib/eligibility.js';
import { sendCommand, describeError } from './lib/native.js';
import { classifyResponse, pickBest } from './lib/media-sniffer.js';
import { record, clear, getCaptures } from './lib/captures.js';
import { collectMediaOnPage, collectSelectedLinks, collectDownloadLinksOnPage } from './lib/page-scan.js';
import { YOUTUBE_FORMATS, YOUTUBE_URL_PATTERNS, canonicalYouTubeUrl, isYouTubeVideoUrl, normalizeYouTubeFormat } from './lib/youtube.js';

const MENU = Object.freeze({
  link: 'fetchly-link',
  media: 'fetchly-media',
  selection: 'fetchly-selection',
  page: 'fetchly-page',
  pageLinks: 'fetchly-page-links',
  ytPage: 'fetchly-yt-page',
  ytLink: 'fetchly-yt-link',
});

function notify(title, message) {
  chrome.notifications.create({ type: 'basic', iconUrl: 'icons/icon128.png', title, message: message || ' ' });
}

function createMenus() {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({ id: MENU.link, title: 'Download link with Fetchly', contexts: ['link'] });
    chrome.contextMenus.create({ id: MENU.media, title: 'Download media with Fetchly', contexts: ['video', 'audio'] });
    chrome.contextMenus.create({ id: MENU.selection, title: 'Download links in selection with Fetchly', contexts: ['selection'] });
    chrome.contextMenus.create({ id: MENU.page, title: 'Find downloadable media on this page', contexts: ['page'] });
    chrome.contextMenus.create({ id: MENU.pageLinks, title: 'Find downloadable links on this page', contexts: ['page'] });

    chrome.contextMenus.create({
      id: MENU.ytPage, title: 'Download this YouTube video with Fetchly', contexts: ['page'],
      documentUrlPatterns: [...YOUTUBE_URL_PATTERNS],
    });
    chrome.contextMenus.create({
      id: MENU.ytLink, title: 'Download YouTube video with Fetchly', contexts: ['link'],
      targetUrlPatterns: [...YOUTUBE_URL_PATTERNS],
    });
    for (const [parentId, contexts] of [[MENU.ytPage, ['page']], [MENU.ytLink, ['link']]]) {
      for (const f of YOUTUBE_FORMATS) {
        chrome.contextMenus.create({ id: `${parentId}|${f.id}`, parentId, title: f.label, contexts });
      }
    }
  });
}

chrome.runtime.onInstalled.addListener((details) => {
  createMenus();
  if (details.reason === 'install') chrome.runtime.openOptionsPage();
});

// ---------------------------------------------------------------------------
// Intelligent browser-download interception
// ---------------------------------------------------------------------------
// Recent response metadata lets the detector see server evidence that is not present on
// chrome.downloads.DownloadItem, especially Content-Disposition and the final MIME type.
const responseHints = new Map();
const handledDownloads = new Set();
const pendingDownloads = new Map();
const MAX_RESPONSE_HINTS = 800;
const RESPONSE_HINT_TTL_MS = 60_000;

function headerValue(headers, name) {
  const wanted = name.toLowerCase();
  return (headers ?? []).find((h) => String(h?.name ?? '').toLowerCase() === wanted)?.value ?? '';
}

function rememberResponse(url, headers) {
  if (!isHttpUrl(url)) return;
  const contentType = headerValue(headers, 'content-type');
  const contentDisposition = headerValue(headers, 'content-disposition');
  const contentLength = Number(headerValue(headers, 'content-length'));
  responseHints.set(url, {
    mime: contentType,
    contentDisposition,
    size: Number.isFinite(contentLength) && contentLength > 0 ? contentLength : -1,
    seenAt: Date.now(),
  });

  if (responseHints.size > MAX_RESPONSE_HINTS) {
    const oldest = [...responseHints.entries()]
      .sort((a, b) => a[1].seenAt - b[1].seenAt)
      .slice(0, Math.ceil(MAX_RESPONSE_HINTS * 0.2));
    for (const [key] of oldest) responseHints.delete(key);
  }
}

function getResponseHint(url) {
  const hint = responseHints.get(url);
  if (!hint) return undefined;
  if (Date.now() - hint.seenAt > RESPONSE_HINT_TTL_MS) {
    responseHints.delete(url);
    return undefined;
  }
  return hint;
}

chrome.webRequest.onHeadersReceived.addListener(
  (details) => rememberResponse(details.url, details.responseHeaders),
  { urls: ['http://*/*', 'https://*/*'], types: ['main_frame', 'sub_frame', 'xmlhttprequest', 'other', 'media'] },
  ['responseHeaders'],
);

chrome.webRequest.onBeforeRedirect.addListener(
  (details) => {
    // Keep the redirecting response metadata attached to the original URL as well.
    // This helps signed-download chains where the browser changes URL before onCreated.
    rememberResponse(details.url, details.responseHeaders);
  },
  { urls: ['http://*/*', 'https://*/*'], types: ['main_frame', 'sub_frame', 'xmlhttprequest', 'other'] },
  ['responseHeaders'],
);

async function getBrowserCookieHeader(url) {
  if (!isHttpUrl(url) || !chrome.cookies?.getAll) return undefined;
  try {
    const cookies = await chrome.cookies.getAll({ url });
    if (!cookies.length) return undefined;
    const header = cookies
      .filter((c) => c?.name && typeof c.value === 'string')
      .map((c) => `${c.name}=${c.value}`)
      .join('; ');
    return header ? header.slice(0, 16384) : undefined;
  } catch {
    return undefined;
  }
}

async function interceptBrowserDownload(item) {
  if (!item || handledDownloads.has(item.id)) return;
  const settings = await loadSettings();
  const hint = getResponseHint(item.finalUrl) ?? getResponseHint(item.url);
  const verdict = evaluateDownload(item, settings, hint);
  if (!verdict.intercept) return;

  handledDownloads.add(item.id);
  pendingDownloads.delete(item.id);

  const cookieUrl = verdict.url;
  const cookieHeader = await getBrowserCookieHeader(cookieUrl);
  const result = await sendCommand('add_download', {
    url: verdict.url,
    source: 'browser',
    ...(verdict.referrer ? { referrer: verdict.referrer } : {}),
    ...(verdict.fileName ? { fileName: verdict.fileName } : {}),
    ...(cookieHeader ? { cookieHeader } : {}),
    ...(navigator.userAgent ? { userAgent: navigator.userAgent } : {}),
    ...(item.mime ? { mime: item.mime } : {}),
  });

  if (result.ok) {
    // Keep the browser download alive until Fetchly has accepted the request.
    // If the native host/app is unavailable, the original browser transfer is untouched.
    try {
      await chrome.downloads.cancel(item.id);
      await chrome.downloads.erase({ id: item.id });
    } catch {
      // The browser may have completed/cancelled it between evaluation and cancellation.
    }
    if (settings.notifyOnSend) {
      notify(
        result.data.duplicate ? 'Already in Fetchly' : 'Sent to Fetchly',
        result.data.fileName || verdict.fileName || 'Download added',
      );
    }
    return;
  }

  handledDownloads.delete(item.id);
  if (settings.fallbackToBrowser) {
    notify('Fetchly unavailable - continuing in the browser', describeError(result.error));
  } else {
    try { await chrome.downloads.cancel(item.id); } catch { /* browser may already be done */ }
    notify('Download not started', describeError(result.error));
  }
}

function scheduleRecheck(itemId) {
  if (pendingDownloads.has(itemId) || handledDownloads.has(itemId)) return;
  const timer = setTimeout(async () => {
    pendingDownloads.delete(itemId);
    try {
      const [item] = await chrome.downloads.search({ id: itemId });
      if (item) await interceptBrowserDownload(item);
    } catch { /* download may have disappeared */ }
  }, 350);
  pendingDownloads.set(itemId, timer);
}

chrome.downloads.onCreated.addListener((item) => {
  // Evaluate immediately for obvious attachments, then re-check after the browser resolves
  // filename/finalUrl/MIME metadata. This catches signed URLs without stealing ordinary pages.
  interceptBrowserDownload(item);
  scheduleRecheck(item.id);
});

chrome.downloads.onChanged.addListener((delta) => {
  if (handledDownloads.has(delta.id)) return;
  if (delta.finalUrl || delta.filename || delta.mime || delta.fileSize || delta.state) {
    scheduleRecheck(delta.id);
  }
});

chrome.downloads.onErased.addListener((id) => {
  handledDownloads.delete(id);
  const timer = pendingDownloads.get(id);
  if (timer) clearTimeout(timer);
  pendingDownloads.delete(id);
});

// ---------------------------------------------------------------------------
// Video / audio detection (network responses seen per tab)
// ---------------------------------------------------------------------------
async function refreshBadge(tabId) {
  try {
    const { items } = await getCaptures(tabId);
    await chrome.action.setBadgeBackgroundColor({ tabId, color: '#2563eb' });
    await chrome.action.setBadgeText({ tabId, text: items.length ? String(Math.min(items.length, 99)) : '' });
  } catch { /* tab closed */ }
}

chrome.webRequest.onResponseStarted.addListener(
  async (details) => {
    if (details.tabId < 0) return;
    const hit = classifyResponse(details);
    if (!hit) return;
    const settings = await loadSettings();
    if (!settings.enabled || !settings.sniffMedia) return;
    await record(details.tabId, hit);
    refreshBadge(details.tabId);
  },
  { urls: ['http://*/*', 'https://*/*'], types: ['media', 'xmlhttprequest', 'other'] },
  ['responseHeaders'],
);

chrome.webNavigation?.onCommitted?.addListener((d) => {
  if (d.frameId === 0) { clear(d.tabId).then(() => refreshBadge(d.tabId)); }
});
chrome.tabs.onRemoved.addListener((tabId) => { clear(tabId); });

// ---------------------------------------------------------------------------
// Messages from the page button (content script)
// ---------------------------------------------------------------------------
chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (sender.id !== chrome.runtime.id || msg?.type !== 'fetchly-download') return false;
  handlePageButton(msg, sender).then(sendResponse, () => sendResponse({ ok: false, message: 'Something went wrong.' }));
  return true;
});

async function handlePageButton(msg, sender) {
  const settings = await loadSettings();
  if (!settings.enabled) return { ok: false, message: 'Fetchly integration is off.' };

  if (msg.kind !== 'image') {
    const pageUrl = [msg.pageUrl, sender.tab?.url].find((u) => isYouTubeVideoUrl(u));
    if (pageUrl) {
      const r = await sendYouTube(pageUrl, settings.youtubeFormat, 'page-button');
      return { ok: r.ok, message: r.message };
    }
  }

  let url = isHttpUrl(msg.url) ? msg.url : '';
  if (!url || isStreamingManifest(url)) {
    const kind = msg.kind === 'image' ? undefined : 'video';
    const best = kind ? pickBest((await getCaptures(sender.tab?.id)).items, kind) ?? pickBest((await getCaptures(sender.tab?.id)).items, 'audio') : undefined;
    if (!best) {
      return { ok: false, message: msg.kind === 'image'
        ? 'This image has no downloadable address.'
        : 'No video file found. Play it for a few seconds and try again (streams/DRM cannot be saved).' };
    }
    url = best.url;
  }

  const referrer = isHttpUrl(msg.pageUrl) ? msg.pageUrl : sender.tab?.url;
  const r = await sendCommand('add_download', { url, source: 'page-button', ...(isHttpUrl(referrer) ? { referrer } : {}) });
  if (r.ok) return { ok: true, message: r.data.duplicate ? 'Already in Fetchly' : 'Sent to Fetchly' };
  return { ok: false, message: describeError(r.error) };
}

async function sendYouTube(url, format, source) {
  const link = canonicalYouTubeUrl(url);
  if (!link) return { ok: false, message: 'This is not a YouTube video link.' };

  const r = await sendCommand('add_download', { url: link, media: normalizeYouTubeFormat(format), source });
  if (r.ok) return { ok: true, message: r.data.duplicate ? 'Already in Fetchly' : 'Sent to Fetchly' };
  return { ok: false, message: describeError(r.error) };
}

async function sendUrls(urls, source, referrer) {
  const settings = await loadSettings();
  if (!settings.enabled) {
    notify('Fetchly integration is off', 'Turn it on in the Fetchly popup or settings.');
    return;
  }

  const list = uniqueHttpUrls(urls);
  if (list.length === 0) {
    notify('Nothing to download', 'No http(s) link was found.');
    return;
  }

  let added = 0;
  let duplicates = 0;
  let lastError = null;
  for (const url of list) {
    const r = await sendCommand('add_download', { url, source, ...(isHttpUrl(referrer) ? { referrer } : {}) });
    if (r.ok) {
      if (r.data.duplicate) duplicates++; else added++;
    } else {
      lastError = r.error;
      if (['host_not_installed', 'host_not_allowed', 'app_unavailable', 'timeout'].includes(r.error.code)) break;
    }
  }

  if (lastError && added === 0 && duplicates === 0) {
    notify('Could not send to Fetchly', describeError(lastError));
  } else if (settings.notifyOnSend) {
    const parts = [];
    if (added) parts.push(`${added} added`);
    if (duplicates) parts.push(`${duplicates} already queued`);
    if (lastError) parts.push('some failed: ' + describeError(lastError));
    notify('Fetchly', parts.join(', '));
  }
}

async function runScan(tabId, func) {
  try {
    const [injection] = await chrome.scripting.executeScript({ target: { tabId }, func });
    return injection?.result;
  } catch {
    return undefined;
  }
}

function explainNoMedia(scan) {
  if (scan?.drm) return 'This page uses DRM-protected media. Fetchly cannot and will not download it.';
  if (scan && (scan.blobCount > 0 || scan.manifestCount > 0)) {
    return 'This page streams video in encrypted or segmented pieces (blob/HLS/DASH). Ordinary HTTP downloads cannot capture it.';
  }
  return 'No directly downloadable audio or video was found on this page.';
}

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  const [menuId, ytFormat] = String(info.menuItemId).split('|');
  if (ytFormat && (menuId === MENU.ytPage || menuId === MENU.ytLink)) {
    const settings = await loadSettings();
    if (!settings.enabled) {
      notify('Fetchly integration is off', 'Turn it on in the Fetchly popup or settings.');
      return;
    }
    const url = menuId === MENU.ytLink ? info.linkUrl : (info.pageUrl ?? tab?.url);
    const r = await sendYouTube(url, ytFormat, 'context-menu');
    if (!r.ok) notify('Could not send to Fetchly', r.message);
    else if (settings.notifyOnSend) notify('Fetchly', r.message);
    return;
  }

  switch (info.menuItemId) {
    case MENU.link:
      await sendUrls([info.linkUrl], 'context-menu', info.pageUrl);
      break;

    case MENU.media: {
      const src = info.srcUrl ?? '';
      if (src.startsWith('blob:')) {
        notify('Cannot download this media', 'The page plays it from a blob: URL that only exists inside the page.');
      } else if (isStreamingManifest(src)) {
        notify('Cannot download this media', 'This is a streaming playlist (HLS/DASH), not a single file.');
      } else {
        await sendUrls([src], 'context-menu');
      }
      break;
    }

    case MENU.selection: {
      const links = tab?.id != null ? await runScan(tab.id, collectSelectedLinks) : undefined;
      if (links?.length) await sendUrls(links, 'selection');
      else notify('Nothing to download', 'No http(s) links were found in the selection.');
      break;
    }

    case MENU.page: {
      const scan = tab?.id != null ? await runScan(tab.id, collectMediaOnPage) : undefined;
      if (scan?.urls?.length) await sendUrls(scan.urls, 'page-scan');
      else notify('No downloadable media', explainNoMedia(scan));
      break;
    }

    case MENU.pageLinks: {
      const links = tab?.id != null ? await runScan(tab.id, collectDownloadLinksOnPage) : undefined;
      if (links?.length) await sendUrls(links, 'page-links', tab?.url);
      else notify('No likely downloads found', 'Fetchly did not find links that look like files or download endpoints.');
      break;
    }
  }
});
