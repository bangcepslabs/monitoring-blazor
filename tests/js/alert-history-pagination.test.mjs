import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/AlertHistory.razor', import.meta.url), 'utf8');

test('alert history result range reports the database total instead of the current page size', () => {
  assert.match(markup, /전체 \{TotalAlertCount\}개/);
  assert.match(markup, /of \{TotalAlertCount\} alerts/);
  assert.doesNotMatch(markup, /FilteredAlerts\.Count/);
});
