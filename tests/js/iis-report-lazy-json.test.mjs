import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Layout/SettingsPanel.razor', import.meta.url), 'utf8');
const codeBehind = await readFile(new URL('../../Components/Layout/SettingsPanel.LogOperations.cs', import.meta.url), 'utf8');

test('IIS report JSON is serialized only when viewed or downloaded', () => {
  assert.match(codeBehind, /_iisReportEntry = latest/);
  assert.match(codeBehind, /private string\? GetIisReportJson\(\)[\s\S]*?JsonSerializer\.Serialize\(_iisReportEntry, IisReportJsonOptions\)/);
  assert.match(codeBehind, /var json = GetIisReportJson\(\)/);
  assert.match(codeBehind, /ShowIisReportJson = false;[\s\S]*?_iisReportRawJson = null;/);
  assert.match(codeBehind, /else if \(GetIisReportJson\(\) is not null\)/);
  assert.doesNotMatch(codeBehind, /JsonSerializer\.Serialize\(latest/);
  assert.match(markup, /@onclick="ToggleIisReportJsonView" disabled="@\(_iisReportEntry is null\)"/);
  assert.match(markup, /@onclick="DownloadIisReportAsync" disabled="@\(_iisReportEntry is null\)"/);
});
