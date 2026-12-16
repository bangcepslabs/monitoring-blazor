import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Layout/SettingsPanel.razor', import.meta.url), 'utf8');
const codeBehind = (await Promise.all([
  readFile(new URL('../../Components/Layout/SettingsPanel.razor.cs', import.meta.url), 'utf8'),
  readFile(new URL('../../Components/Layout/SettingsPanel.Save.cs', import.meta.url), 'utf8')
])).join('\n');

test('settings panel announces success and failure feedback with the correct urgency', () => {
  assert.match(markup, /role="@\(StatusMessageIsError \? "alert" : "status"\)"/);
  assert.match(markup, /aria-live="@\(StatusMessageIsError \? "assertive" : "polite"\)"/);
  assert.match(markup, /StatusMessageIsError \? "alert-danger" : "alert-secondary"/);
  assert.match(codeBehind, /var statusMessage = failedSettings\.Count == 0\s+\? Language\.T\("[^"]*", "Settings saved\."\)/);
  assert.match(codeBehind, /SetStatusMessage\(statusMessage, isError: failedSettings\.Count > 0\)/);
  assert.match(codeBehind, /SetStatusFailure\(ex, SettingsPanelOperation\.SaveSettings\)/);
  assert.match(codeBehind, /private void SetStatusMessage\(string\? message, bool isError = false\)/);
  assert.match(codeBehind, /private void SetStatusFailure\(Exception exception, SettingsPanelOperation operation\)/);
});
