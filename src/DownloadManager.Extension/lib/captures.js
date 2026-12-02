// Per-tab list of media seen on the network, kept in chrome.storage.session (cleared when the browser closes).
import { addCapture } from './media-sniffer.js';

const key = (tabId) => `captures:${tabId}`;
let queue = Promise.resolve(); // serialises read-modify-write so concurrent responses are not lost

export async function getCaptures(tabId, area = globalThis.chrome?.storage?.session) {
  if (!area || tabId == null || tabId < 0) return { items: [], streams: 0 };
  const stored = await area.get(key(tabId));
  return stored[key(tabId)] ?? { items: [], streams: 0 };
}

export function record(tabId, capture, area = globalThis.chrome?.storage?.session) {
  if (!area || tabId == null || tabId < 0) return Promise.resolve(undefined);
  queue = queue.then(async () => {
    const next = addCapture(await getCaptures(tabId, area), capture);
    await area.set({ [key(tabId)]: next });
    return next;
  }).catch(() => undefined);
  return queue;
}

export function clear(tabId, area = globalThis.chrome?.storage?.session) {
  if (!area || tabId == null) return Promise.resolve();
  queue = queue.then(() => area.remove(key(tabId))).catch(() => undefined);
  return queue;
}
