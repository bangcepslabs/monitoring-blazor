import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const loginMarkup = await readFile(new URL('../../Components/Pages/Login.razor', import.meta.url), 'utf8');

test('remember me is an explicit opt-in for a persistent session', () => {
  const checkbox = loginMarkup.match(/<input\b(?=[^>]*\bid="login-remember")[^>]*>/i)?.[0];

  assert.ok(checkbox, 'the remember-me checkbox exists');
  assert.doesNotMatch(checkbox, /\bchecked(?:\s|=|\/?>)/i);
});
