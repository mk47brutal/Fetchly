// Versioned JSON protocol over Native Messaging. See DownloadManager.Core/Ipc/IpcProtocol.cs.
export const HOST_NAME = 'com.fetchly.nativehost';
export const PROTOCOL_VERSION = 1;
export const COMMANDS = Object.freeze([
  'ping', 'get_status', 'add_download', 'pause_download', 'resume_download',
  'cancel_download', 'get_recent_downloads', 'open_downloads_folder',
]);

let counter = 0;
export function buildRequest(command, payload = {}) {
  if (!COMMANDS.includes(command)) throw new Error(`Unknown command: ${command}`);
  counter = (counter + 1) % 1_000_000;
  return { v: PROTOCOL_VERSION, id: `${Date.now().toString(36)}-${counter}`, command, payload };
}

export function classifyNativeError(err) {
  const message = String(err?.message ?? err ?? 'Unknown error');
  if (/not found/i.test(message)) {
    return { code: 'host_not_installed', message: 'The Fetchly native host is not installed or not registered for this browser.' };
  }
  if (/forbidden/i.test(message)) {
    return { code: 'host_not_allowed', message: 'The native host does not allow this extension ID. Re-run the registration script.' };
  }
  if (/exited|disconnected|closed/i.test(message)) {
    return { code: 'host_exited', message: 'The native host exited unexpectedly.' };
  }
  return { code: 'native_error', message };
}

function defaultSend(request) {
  return globalThis.chrome.runtime.sendNativeMessage(HOST_NAME, request);
}

/**
 * Sends one command. Always resolves to { ok:true, data } or { ok:false, error:{code,message} }.
 * `send` is injectable for tests.
 */
export async function sendCommand(command, payload = {}, { timeoutMs = 20000, send = defaultSend } = {}) {
  const request = buildRequest(command, payload);
  let timer;
  try {
    const response = await Promise.race([
      Promise.resolve(send(request)),
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('timeout')), timeoutMs); }),
    ]);

    if (!response || typeof response !== 'object' || response.v !== PROTOCOL_VERSION) {
      return { ok: false, error: { code: 'bad_response', message: 'The native host sent an unexpected reply.' } };
    }
    if (response.ok) return { ok: true, data: response.data ?? {} };
    const e = response.error ?? {};
    return { ok: false, error: { code: String(e.code ?? 'error'), message: String(e.message ?? 'The request failed.') } };
  } catch (err) {
    if (String(err?.message) === 'timeout') {
      return { ok: false, error: { code: 'timeout', message: 'The native host did not answer in time.' } };
    }
    return { ok: false, error: classifyNativeError(err) };
  } finally {
    clearTimeout(timer);
  }
}

/** Short human text for an error code, for popups and notifications. */
export function describeError(error) {
  switch (error?.code) {
    case 'host_not_installed': return 'Native host not installed. Run the Fetchly setup script, then restart the browser.';
    case 'host_not_allowed': return 'This extension is not allowed by the native host. Re-run the registration script.';
    case 'app_unavailable': return 'The Fetchly app is not running.';
    case 'license_required': return error?.message ?? 'Your Fetchly trial has ended. Open Fetchly and activate a license.';
    case 'timeout': return 'Fetchly did not respond in time.';
    default: return error?.message ?? 'Something went wrong.';
  }
}
