import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const statusMessage = markup.match(/<div[^>]*class="alert alert-secondary mb-0"[^>]*>\s*@Language\.Localize\(SqlTargetStatusMessage\)/)?.[0];

test('SQL target save feedback is announced as a polite status update', () => {
  assert.ok(statusMessage, 'SQL target settings feedback exists');
  assert.match(statusMessage, /role="status"/);
  assert.match(statusMessage, /aria-live="polite"/);
});
