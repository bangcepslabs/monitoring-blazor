import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/AdminUsers.razor', import.meta.url), 'utf8');

test('each user management action identifies its user', () => {
  assert.match(markup, /SelectMember\(member\.Id\)" aria-label="@Language\.T\(\$"사용자 관리: \{member\.UserName\}", \$"Manage user: \{member\.UserName\}"\)"/);
  assert.match(markup, /Language\.T\("관리", "Manage"\)/);
});
