import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const styles = await readFile(new URL('../../Components/Pages/Home.razor.css', import.meta.url), 'utf8');
const codeBehind = (await Promise.all([
  readFile(new URL('../../Components/Pages/Home.razor.cs', import.meta.url), 'utf8'),
  readFile(new URL('../../Components/Pages/Home.ClientUi.cs', import.meta.url), 'utf8')
])).join('\n');

test('alert rules panel uses a persistent native dialog controlled by its trigger', () => {
  assert.match(markup, /<dialog[^>]*class="alert-modal"[^>]*aria-labelledby="alert-rules-title"[^>]*@ref="_alertDialog"/);
  assert.match(markup, /aria-expanded="@ShowAlertPanel"[^>]*aria-controls="alert-rules-dialog"/);
  assert.match(styles, /\.alert-modal:not\(\[open\]\)\s*\{[^}]*display:\s*none/);
  assert.match(codeBehind, /accessibleDialog\.bind"\s*,\s*_alertDialog\s*,\s*_alertDialogRef\s*,\s*nameof\(OnAlertDialogClosedAsync\)/);
  assert.match(codeBehind, /\[JSInvokable\][\s\S]*OnAlertDialogClosedAsync\(\)/);

  const alertToggle = codeBehind.match(/private void ToggleAlertPanel\(\)[\s\S]*?\n    \}/)?.[0];
  assert.ok(alertToggle, 'alert dialog trigger handler exists');
  assert.doesNotMatch(alertToggle, /ShowManageMenu\s*=\s*false/, 'the dialog opener stays mounted for focus restoration');
});

test('manage actions use a persistent disclosure group with a live control target', () => {
  assert.match(markup, /aria-expanded="@ShowManageMenu" aria-controls="dashboard-manage-menu"/);
  assert.match(markup, /<div class="dashboard-menu-popover" id="dashboard-manage-menu" role="group"[^>]*hidden="@\(!ShowManageMenu\)"/);
  assert.doesNotMatch(markup, /role="menu"/);
});
