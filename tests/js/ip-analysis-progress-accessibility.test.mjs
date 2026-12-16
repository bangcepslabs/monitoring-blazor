import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/IpAnalysis.razor', import.meta.url), 'utf8');

test('single IP lookup announces its pending state to assistive technology', () => {
  assert.match(markup, /@if \(IsLoading\)[\s\S]*?<div role="status" aria-live="polite" aria-atomic="true" class="visually-hidden">[\s\S]*?Looking up IP location information\./);
});
