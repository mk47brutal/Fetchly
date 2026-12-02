// Captures what the browser knew about a download so Fetchly can repeat the request exactly.
// Works in a classic or module service worker: it sets self.FetchlyCapture.
async function cookieHeaderFor(url) {
  try {
    const cookies = await chrome.cookies.getAll({ url });
    return cookies.map(c => `${c.name}=${c.value}`).join("; ");
  } catch { return ""; }
}

self.FetchlyCapture = {
  // item = chrome.downloads.DownloadItem (from chrome.downloads.onCreated)
  async buildContext(item) {
    const finalUrl = item.finalUrl && item.finalUrl !== item.url ? item.finalUrl : null;
    let cookies = await cookieHeaderFor(finalUrl || item.url);
    if (!cookies && finalUrl) cookies = await cookieHeaderFor(item.url);
    return {
      url: item.url,
      finalUrl,
      referrer: item.referrer || null,
      userAgent: navigator.userAgent,
      cookies,
      mime: item.mime || null
    };
  }
};
