import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/ServerGroups.razor', import.meta.url), 'utf8');
const feedback = markup.match(/<div[^>]*class="alert[^>]*>\s*@Language\.Localize\(_message\)/)?.[0];

test('server-group errors are urgent while successful saves are polite status updates', () => {
  assert.ok(feedback, 'server-group feedback exists');
  assert.match(feedback, /role="@\(_isError \? "alert" : "status"\)"/);
  assert.match(feedback, /aria-live="@\(_isError \? "assertive" : "polite"\)"/);
});

test('each row save button names its server', () => {
  assert.match(markup, /SaveAsync\(row\)" aria-label="@Language\.T\(\$"서버 정보 저장: \{row\.Hostname\}", \$"Save server metadata: \{row\.Hostname\}"\)"/);
});
