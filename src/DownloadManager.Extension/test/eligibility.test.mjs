import test from 'node:test';
import assert from 'node:assert/strict';
import {
  evaluateDownload, isExcluded, normalizeSite, isHttpUrl, uniqueHttpUrls, isStreamingManifest,
  parseContentDisposition, scoreDownload,
} from '../lib/eligibility.js';
import { DEFAULT_SETTINGS, normalizeSettings } from '../lib/settings.js';

const on = { ...DEFAULT_SETTINGS, enabled: true };
const item = (extra = {}) => ({ id: 1, url: 'https://files.example.com/a.zip', state: 'in_progress', fileSize: -1, ...extra });

test('integration is opt-in: default settings never intercept', () => {
  assert.equal(DEFAULT_SETTINGS.enabled, false);
  assert.equal(evaluateDownload(item(), DEFAULT_SETTINGS).intercept, false);
});

test('eligible http and https downloads are intercepted', () => {
  assert.equal(evaluateDownload(item(), on).intercept, true);
  assert.equal(evaluateDownload(item({ url: 'http://x.example.com/a.iso' }), on).intercept, true);
});

test('finalUrl is preferred after redirects', () => {
  const v = evaluateDownload(item({ finalUrl: 'https://cdn.example.net/real.zip' }), on);
  assert.equal(v.url, 'https://cdn.example.net/real.zip');
});

test('non-http schemes are left to the browser', () => {
  for (const url of ['blob:https://x.com/abc', 'data:text/plain;base64,AAAA', 'file:///C:/a.zip', 'ftp://x.com/a', 'javascript:alert(1)']) {
    assert.equal(evaluateDownload(item({ url }), on).intercept, false, url);
  }
});

test('downloads started by an extension (including our own fallback) are never intercepted', () => {
  assert.equal(evaluateDownload(item({ byExtensionId: 'abc' }), on).intercept, false);
});

test('when interception is switched off, downloads stay with the browser', () => {
  assert.equal(evaluateDownload(item(), { ...on, interceptDownloads: false }).intercept, false);
});

test('excluded sites match host, subdomains, redirect target and referrer', () => {
  const s = { ...on, excludedSites: ['example.com'] };
  assert.equal(evaluateDownload(item(), s).reason, 'excluded-site');
  assert.equal(evaluateDownload(item({ url: 'https://dl.other.net/a.zip', referrer: 'https://www.example.com/page' }), s).reason, 'excluded-site');
  assert.equal(evaluateDownload(item({ url: 'https://other.net/a.zip', finalUrl: 'https://cdn.example.com/a.zip' }), s).reason, 'excluded-site');
  assert.equal(evaluateDownload(item({ url: 'https://notexample.com/a.zip' }), s).intercept, true);
});

test('minimum size filter only applies when the size is known', () => {
  const s = { ...on, minSizeMB: 5 };
  assert.equal(evaluateDownload(item({ fileSize: 1024 }), s).reason, 'too-small');
  assert.equal(evaluateDownload(item({ fileSize: 50 * 1024 * 1024 }), s).intercept, true);
  assert.equal(evaluateDownload(item({ fileSize: -1 }), s).intercept, true);
});

test('normalizeSite accepts hosts, wildcards and URLs; rejects junk', () => {
  assert.equal(normalizeSite('Example.COM'), 'example.com');
  assert.equal(normalizeSite('*.example.com'), 'example.com');
  assert.equal(normalizeSite('https://www.example.com/path?x=1'), 'www.example.com');
  assert.equal(normalizeSite('localhost'), 'localhost');
  for (const bad of ['', '   ', 'not a host', 'http://', 'a/b', 42, null, undefined, '*.']) {
    assert.equal(normalizeSite(bad), null, String(bad));
  }
});

test('isExcluded handles invalid URLs without throwing', () => {
  assert.equal(isExcluded('not a url', ['example.com']), false);
});

test('settings normalisation repairs bad stored data', () => {
  const s = normalizeSettings({ enabled: 'yes', minSizeMB: -4, excludedSites: ['Example.com', 'junk junk', 'example.com'], extra: 1 });
  assert.equal(s.enabled, false);
  assert.equal(s.minSizeMB, 0);
  assert.deepEqual(s.excludedSites, ['example.com']);
  assert.equal('extra' in s, false);
});

test('url helpers', () => {
  assert.equal(isHttpUrl('https://a.com'), true);
  assert.equal(isHttpUrl('mailto:a@b.c'), false);
  assert.deepEqual(uniqueHttpUrls(['https://a.com/x', 'https://a.com/x', 'ftp://a.com/y', 'bad']), ['https://a.com/x']);
  assert.equal(uniqueHttpUrls(Array.from({ length: 80 }, (_, i) => `https://a.com/${i}`)).length, 50);
  assert.equal(isStreamingManifest('https://a.com/v/master.m3u8?token=1'), true);
  assert.equal(isStreamingManifest('https://a.com/v.mp4'), false);
});

test('HTML pages are left to the browser unless other strong download evidence exists', () => {
  assert.equal(evaluateDownload(item({ mime: 'text/html; charset=utf-8' }), on).reason, 'low-confidence');
  assert.equal(evaluateDownload(item({ mime: 'application/x-rar-compressed' }), on).intercept, true);
  assert.equal(evaluateDownload(item({ mime: '' }), on).intercept, true);
});

test('Content-Disposition attachment can identify extensionless downloads', () => {
  const parsed = parseContentDisposition('attachment; filename="release.bin"');
  assert.equal(parsed.attachment, true);
  assert.equal(parsed.fileName, 'release.bin');

  const v = evaluateDownload(
    item({ url: 'https://downloads.example.com/get?id=123', filename: 'get' }),
    on,
    { mime: 'text/html', contentDisposition: 'attachment; filename="release.bin"', size: 12 * 1024 * 1024 },
  );
  assert.equal(v.intercept, true);
  assert.equal(v.fileName, 'release.bin');
});

test('signed redirects and download-style endpoints accumulate confidence', () => {
  const v = evaluateDownload(
    item({
      url: 'https://site.example/download?id=123',
      finalUrl: 'https://cdn.example.net/a9f7c1',
      filename: 'a9f7c1',
      fileSize: 20 * 1024 * 1024,
      mime: 'application/octet-stream',
    }),
    on,
  );
  assert.equal(v.intercept, true);
  assert.equal(v.reason, 'high-confidence');
  assert.ok(v.score >= 55);
});

test('low-confidence ordinary HTML navigation is not captured', () => {
  const v = evaluateDownload(
    item({ url: 'https://example.com/login', finalUrl: 'https://example.com/login', filename: 'login.html', mime: 'text/html', fileSize: -1 }),
    on,
  );
  assert.equal(v.intercept, false);
  assert.equal(v.reason, 'low-confidence');
});

test('score exposes independent signals for diagnostics', () => {
  const v = scoreDownload(item({ filename: 'installer.exe', mime: 'application/octet-stream', fileSize: 5 * 1024 * 1024 }), undefined);
  assert.ok(v.score >= 55);
  assert.ok(v.reasons.includes('file-extension'));
  assert.ok(v.reasons.includes('binary-mime'));
});

test('referrer and browser file name are passed along when valid', () => {
  const v = evaluateDownload(item({ referrer: 'https://site.example/page', filename: 'C:\\Users\\me\\Downloads\\Game.rar' }), on);
  assert.equal(v.referrer, 'https://site.example/page');
  assert.equal(v.fileName, 'Game.rar');
  const w = evaluateDownload(item({ referrer: 'javascript:alert(1)', filename: '' }), on);
  assert.equal(w.referrer, undefined);
  assert.equal(w.fileName, undefined);
});
