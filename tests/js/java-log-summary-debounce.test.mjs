import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/JavaLogParser.razor', import.meta.url), 'utf8');
const codeBehind = await readFile(new URL('../../Components/Pages/JavaLogParser.razor.cs', import.meta.url), 'utf8');

test('Java log search stays debounced and file parsing cancels when the page closes', () => {
  assert.match(markup, /@bind:event="oninput" @bind:after="QueueSummaryUpdate"/);
  assert.match(markup, /@bind:after="QueueSummaryUpdate" disabled="@IsParsing"/);
  assert.doesNotMatch(markup, /JavaLogViewSummaryBuilder\.Build/);
  assert.match(codeBehind, /AsyncDebouncer _summaryDebouncer = new\(TimeSpan\.FromMilliseconds\(250\)\)/);
  assert.match(codeBehind, /_summaryDebouncer\.ScheduleAsync\(ApplySummaryUpdateAsync\)/);
  assert.match(codeBehind, /cancellationToken: parseCancellation\.Token/);
  assert.match(codeBehind, /JavaParser\.ParseAsync\([\s\S]*?parseCancellation\.Token\)/);
  assert.match(codeBehind, /public void Dispose\(\)[\s\S]*?_parseCancellation\?\.Cancel\(\)[\s\S]*?_summaryDebouncer\.Dispose\(\)/);
});

test('Java log summary work stays outside Razor rendering and exposes pending state', () => {
  assert.doesNotMatch(markup, /JavaLogViewSummaryBuilder\.Build/);
  assert.match(markup, /role="status" aria-live="polite">@Language\.T\("검색 결과를 갱신하고 있습니다\./);
  assert.match(codeBehind, /Summary = JavaLogViewSummaryBuilder\.Build\(ParsedRows, LevelFilter, SearchText, 8, 500\)/);
  assert.match(codeBehind, /_summaryDebouncer\.Cancel\(\)/);
});
