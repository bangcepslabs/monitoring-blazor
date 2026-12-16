import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const styles = await readFile(new URL('../../Components/Pages/Home.razor.css', import.meta.url), 'utf8');
const codeBehind = (await Promise.all([
  readFile(new URL('../../Components/Pages/Home.razor.cs', import.meta.url), 'utf8'),
  readFile(new URL('../../Components/Pages/Home.ClientUi.cs', import.meta.url), 'utf8')
])).join('\n');

test('SQL access panel uses a persistent native dialog controlled by its trigger', () => {
  assert.match(markup, /<dialog[^>]*class="sql-modal"[^>]*aria-labelledby="sql-access-title"[^>]*@ref="_sqlAccessDialog"/);
  assert.match(markup, /aria-expanded="@ShowSqlAccessPanel"[^>]*aria-controls="sql-access-dialog"/);
  assert.match(styles, /\.sql-modal:not\(\[open\]\)\s*\{[^}]*display:\s*none/);
  assert.match(codeBehind, /accessibleDialog\.bind"\s*,\s*_sqlAccessDialog\s*,\s*_sqlDialogRef\s*,\s*nameof\(OnSqlAccessDialogClosedAsync\)/);
  assert.match(codeBehind, /\[JSInvokable\][\s\S]*OnSqlAccessDialogClosedAsync\(\)/);

  const sqlToggle = codeBehind.match(/private void ToggleSqlAccessPanel\(\)[\s\S]*?\n    \}/)?.[0];
  assert.ok(sqlToggle, 'SQL dialog trigger handler exists');
  assert.doesNotMatch(sqlToggle, /ShowManageMenu\s*=\s*false/, 'the dialog opener stays mounted for focus restoration');
});
