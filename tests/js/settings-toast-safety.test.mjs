import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const source = await readFile(new URL('../../wwwroot/js/settings.js', import.meta.url), 'utf8');
const showToast = source.slice(source.indexOf('  function showToast('), source.indexOf('  function removeToast('));

test('toast renders messages as text without parsing HTML', () => {
  assert.ok(showToast.startsWith('  function showToast('));
  assert.doesNotMatch(showToast, /\.innerHTML\s*=/);
  assert.match(showToast, /messageElement\.textContent\s*=\s*message/);
  assert.match(showToast, /toast\.append\(icon, messageElement, closeButton\)/);
});
