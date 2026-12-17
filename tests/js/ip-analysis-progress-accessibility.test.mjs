import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/IpAnalysis.razor', import.meta.url), 'utf8');

test('single IP lookup announces its pending state to assistive technology', () => {
  assert.match(markup, /@if \(IsLoading\)[\s\S]*?<div role="status" aria-live="polite" aria-atomic="true" class="visually-hidden">[\s\S]*?Looking up IP location information\./);
});

test('IP lookup discloses external provider transfer and free API restrictions', () => {
  assert.match(markup, /role="note"[\s\S]*?Queried IP addresses are sent to the external ip-api service[\s\S]*?uses unencrypted HTTP and is limited to non-commercial environments/);
  assert.match(markup, /href="https:\/\/ip-api\.com\/docs\/legal" target="_blank" rel="noopener noreferrer"/);
});
