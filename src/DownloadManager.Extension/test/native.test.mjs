import test from 'node:test';
import assert from 'node:assert/strict';
import { buildRequest, sendCommand, classifyNativeError, COMMANDS, PROTOCOL_VERSION } from '../lib/native.js';

test('requests are versioned and carry a unique id', () => {
  const a = buildRequest('ping');
  const b = buildRequest('ping');
  assert.equal(a.v, PROTOCOL_VERSION);
  assert.equal(a.command, 'ping');
  assert.notEqual(a.id, b.id);
});

test('unknown commands are rejected before sending', () => {
  assert.throws(() => buildRequest('rm_rf'));
});

test('command list matches the documented protocol', () => {
  assert.deepEqual([...COMMANDS].sort(), [
    'add_download', 'cancel_download', 'get_recent_downloads', 'get_status',
    'open_downloads_folder', 'pause_download', 'ping', 'resume_download',
  ]);
});

test('successful replies are unwrapped', async () => {
  const r = await sendCommand('ping', {}, { send: async (req) => ({ v: 1, id: req.id, ok: true, data: { pong: true } }) });
  assert.deepEqual(r, { ok: true, data: { pong: true } });
});

test('error replies keep code and message', async () => {
  const r = await sendCommand('add_download', { url: 'x' }, { send: async () => ({ v: 1, ok: false, error: { code: 'invalid_url', message: 'bad' } }) });
  assert.deepEqual(r, { ok: false, error: { code: 'invalid_url', message: 'bad' } });
});

test('malformed or wrong-version replies are reported, not trusted', async () => {
  for (const reply of [null, 'x', { ok: true }, { v: 2, ok: true }]) {
    const r = await sendCommand('ping', {}, { send: async () => reply });
    assert.equal(r.ok, false);
    assert.equal(r.error.code, 'bad_response');
  }
});

test('missing host is classified', async () => {
  const r = await sendCommand('ping', {}, { send: async () => { throw new Error('Specified native messaging host not found.'); } });
  assert.equal(r.error.code, 'host_not_installed');
  assert.equal(classifyNativeError(new Error('Access to the specified native messaging host is forbidden.')).code, 'host_not_allowed');
  assert.equal(classifyNativeError(new Error('Native host has exited.')).code, 'host_exited');
});

test('slow hosts time out', async () => {
  const r = await sendCommand('ping', {}, { timeoutMs: 30, send: () => new Promise(() => {}) });
  assert.equal(r.error.code, 'timeout');
});
