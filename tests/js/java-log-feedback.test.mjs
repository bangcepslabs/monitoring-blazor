import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/JavaLogParser.razor', import.meta.url), 'utf8');
const codeBehind = await readFile(new URL('../../Components/Pages/JavaLogParser.razor.cs', import.meta.url), 'utf8');

test('Java log parser announces normal progress politely and errors assertively', () => {
  assert.match(markup, /role="@\(StatusMessageIsError \? "alert" : "status"\)"/);
  assert.match(markup, /aria-live="@\(StatusMessageIsError \? "assertive" : "polite"\)"/);
  assert.match(markup, /StatusMessageIsError \? "alert-warning" : "alert-info"/);
  assert.match(codeBehind, /private void SetStatusMessage\(string\? message, bool isError = false\)/);
  assert.match(codeBehind, /SetStatusMessage\(Language\.T\("Java 로그를 파싱하고 있습니다\.", "Parsing Java logs\."\)\)/);
  assert.match(codeBehind, /PageOperationFeedback\.For\(PageOperation\.JavaLogRead, Language\), isError: true/);
});
