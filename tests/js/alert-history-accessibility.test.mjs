import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/AlertHistory.razor', import.meta.url), 'utf8');

test('each alert selection checkbox identifies its host, metric, and timestamp', () => {
  assert.match(markup, /var selectionLabel = Language\.T\([\s\S]*?\{alert\.Hostname\}[\s\S]*?\{Language\.Label\(alert\.Metric\)\}[\s\S]*?\{timestamp\}/);
  assert.match(markup, /aria-label="@selectionLabel"/);
  assert.doesNotMatch(markup, /aria-label="@Language\.T\("알림 선택", "Select alert"\)"/);
});
