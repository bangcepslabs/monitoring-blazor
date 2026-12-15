import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const home = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const account = await readFile(new URL('../../Components/Pages/Account.razor', import.meta.url), 'utf8');

test('recent dashboard alert actions identify the alert', () => {
  assert.match(home, /var alertIdentity = \$"\{alert\.Hostname\}, \{Language\.Label\(alert\.Metric\)\}, \{alert\.TimestampUtc\.ToLocalTime\(\):MM-dd HH:mm:ss\}"/);
  assert.match(home, /AcknowledgeAlert\(alert\)" aria-label="@acknowledgeLabel"/);
});

test('session revoke actions identify the session by IP and creation time', () => {
  assert.match(account, /var sessionIdentity = \$"\{session\.IpAddress \?\? "-"\}, \{session\.CreatedUtc\.ToLocalTime\(\):yyyy-MM-dd HH:mm\}"/);
  assert.match(account, /RevokeSessionAsync\(session\.Id\)" aria-label="@revokeSessionLabel"/);
});
