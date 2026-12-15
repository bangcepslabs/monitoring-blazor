import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const picker = await readFile(new URL('../../Components/FilePicker.razor', import.meta.url), 'utf8');

test('file picker forwards a screen-reader name with a generic fallback', () => {
  assert.match(picker, /aria-label="@\(string\.IsNullOrWhiteSpace\(AccessibleName\)[\s\S]*?: AccessibleName\)"/);
  assert.match(picker, /\[Parameter\] public string\? AccessibleName \{ get; set; \}/);
});

for (const [page, korean, english] of [
  ['IisLogBatchParser', 'IIS 로그 파일 선택', 'Choose IIS log files'],
  ['LogParser', 'IIS 로그 파일 선택', 'Choose IIS log files'],
  ['JavaLogParser', 'Java 로그 파일 선택', 'Choose Java log files']
]) {
  const markup = await readFile(new URL(`../../Components/Pages/${page}.razor`, import.meta.url), 'utf8');
  test(`${page} gives its file picker a specific accessible name`, () => {
    assert.ok(markup.includes(`AccessibleName="@Language.T("${korean}", "${english}")"`));
  });
}
