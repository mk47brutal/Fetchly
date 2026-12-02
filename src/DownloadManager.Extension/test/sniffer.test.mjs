import test from 'node:test';
import assert from 'node:assert/strict';
import { classifyResponse, addCapture, pickBest, totalSize, MIN_MEDIA_BYTES } from '../lib/media-sniffer.js';

const resp = (url, type, extra = {}, status = 200) => ({
  url, statusCode: status,
  responseHeaders: [{ name: 'Content-Type', value: type }, ...Object.entries(extra).map(([name, value]) => ({ name, value: String(value) }))],
});

test('video and audio responses are recognised', () => {
  const v = classifyResponse(resp('https://cdn.example/v.mp4?t=1', 'video/mp4', { 'Content-Length': 5_000_000 }));
  assert.equal(v.kind, 'video');
  assert.equal(v.size, 5_000_000);
  assert.equal(classifyResponse(resp('https://cdn.example/a.mp3', 'audio/mpeg', { 'Content-Length': 4_000_000 })).kind, 'audio');
});

test('octet-stream counts only when the path looks like media', () => {
  assert.equal(classifyResponse(resp('https://x.example/f.mkv', 'application/octet-stream')).kind, 'video');
  assert.equal(classifyResponse(resp('https://x.example/f.zip', 'application/octet-stream')), null);
});

test('range responses report the full size from Content-Range', () => {
  const r = classifyResponse(resp('https://x.example/v.mp4', 'video/mp4', { 'Content-Range': 'bytes 0-1023/9000000', 'Content-Length': 1024 }, 206));
  assert.equal(r.size, 9_000_000);
  assert.equal(totalSize([{ name: 'content-length', value: '12' }]), 12);
});

test('tiny files, errors, segments and non-http are ignored', () => {
  assert.equal(classifyResponse(resp('https://x.example/ad.mp4', 'video/mp4', { 'Content-Length': MIN_MEDIA_BYTES - 1 })), null);
  assert.equal(classifyResponse(resp('https://x.example/v.mp4', 'video/mp4', {}, 404)), null);
  assert.equal(classifyResponse(resp('https://x.example/seg1.ts', 'video/mp2t', { 'Content-Length': 9_000_000 })), null);
  assert.equal(classifyResponse(resp('blob:https://x.example/abc', 'video/mp4')), null);
  assert.equal(classifyResponse(resp('https://x.example/page', 'text/html')), null);
});

test('HLS and DASH playlists are counted as streams, not files', () => {
  assert.equal(classifyResponse(resp('https://x.example/master.m3u8', 'application/vnd.apple.mpegurl')).kind, 'stream');
  assert.equal(classifyResponse(resp('https://x.example/manifest.mpd', 'application/dash+xml')).kind, 'stream');
});

test('captures are de-duplicated by path, newest first, and capped', () => {
  let s = { items: [], streams: 0 };
  s = addCapture(s, { kind: 'video', url: 'https://x.example/v.mp4?range=1', size: 100 });
  s = addCapture(s, { kind: 'video', url: 'https://x.example/v.mp4?range=2', size: -1 });
  assert.equal(s.items.length, 1);
  assert.equal(s.items[0].size, 100);
  for (let i = 0; i < 40; i++) s = addCapture(s, { kind: 'video', url: `https://x.example/${i}.mp4`, size: i }, 30);
  assert.equal(s.items.length, 30);
  assert.equal(addCapture(s, { kind: 'stream' }).streams, 1);
});

test('pickBest prefers the largest known size', () => {
  const items = [{ kind: 'video', url: 'a', size: 10 }, { kind: 'video', url: 'b', size: 500 }, { kind: 'audio', url: 'c', size: 900 }];
  assert.equal(pickBest(items).url, 'b');
  assert.equal(pickBest(items, 'audio').url, 'c');
  assert.equal(pickBest([]), undefined);
});
