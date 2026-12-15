import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/AlertHistory.razor', import.meta.url), 'utf8');

test('alert history result range reports the database total instead of the current page size', () => {
  assert.match(markup, /전체 \{TotalAlertCount\}개/);
  assert.match(markup, /of \{TotalAlertCount\} alerts/);
  assert.doesNotMatch(markup, /FilteredAlerts\.Count/);
});

test('alert history host filter accepts arbitrary host names without page-derived options', () => {
  const hostFilterInput = markup.match(/<input\b[^>]*@bind="HostFilter"[^>]*>/)?.[0];

  assert.ok(hostFilterInput, 'host filter should be a searchable text input');
  assert.match(hostFilterInput, /aria-label=/);
  assert.match(hostFilterInput, /@bind:event="oninput"/);
  assert.doesNotMatch(markup, /<select\b[^>]*@bind="HostFilter"/);
});
