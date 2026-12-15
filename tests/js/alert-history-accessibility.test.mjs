import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/AlertHistory.razor', import.meta.url), 'utf8');

test('each alert selection checkbox identifies its host, metric, and timestamp', () => {
  assert.match(markup, /var alertIdentity = \$"\{alert\.Hostname\}, \{Language\.Label\(alert\.Metric\)\}, \{timestamp\}"/);
  assert.match(markup, /var selectionLabel = Language\.T\([\s\S]*?\{alertIdentity\}/);
  assert.match(markup, /aria-label="@selectionLabel"/);
  assert.doesNotMatch(markup, /aria-label="@Language\.T\("알림 선택", "Select alert"\)"/);
});

test('alert acknowledgement actions include the row identity in their accessible names', () => {
  assert.match(markup, /var acknowledgeLabel = Language\.T\(\$"알림 확인: \{alertIdentity\}", \$"Acknowledge alert: \{alertIdentity\}"\)/);
  assert.match(markup, /var unacknowledgeLabel = Language\.T\(\$"알림 확인 취소: \{alertIdentity\}", \$"Undo acknowledgement: \{alertIdentity\}"\)/);
  assert.match(markup, /UnacknowledgeAsync\(alert\)" aria-label="@unacknowledgeLabel"/);
  assert.match(markup, /AcknowledgeAsync\(alert\)" aria-label="@acknowledgeLabel"/);
});
