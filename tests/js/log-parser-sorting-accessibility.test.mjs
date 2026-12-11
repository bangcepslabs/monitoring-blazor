import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/LogParser.razor', import.meta.url), 'utf8');
const filtering = await readFile(new URL('../../Components/Pages/LogParser.Filtering.cs', import.meta.url), 'utf8');

test('log table sort controls expose sort direction and column semantics', () => {
  const table = markup.match(/<table[^>]*id="log-entries-grid"[^>]*>([\s\S]*?)<\/table>/)?.[1];
  const headerRows = table?.match(/<tr>\s*([\s\S]*?)<\/tr>\s*<tr class="table-filter-row">/)?.[1];
  assert.ok(headerRows, 'sortable column header row exists');

  const headers = [...headerRows.matchAll(/<th\b([^>]*)>([\s\S]*?)<\/th>/g)];
  assert.equal(headers.length, 8, 'all log columns have a header');
  for (const [, attributes, body] of headers) {
    assert.match(attributes, /scope="col"/, 'each header is identified as a column header');
    assert.match(body, /aria-pressed=/, 'each sort button exposes its active state');
    assert.match(body, /SortDirectionLabel\(/, 'each sort button exposes its sort direction');
  }

  assert.match(filtering, /SortAriaValue\(/, 'the primary sort is exposed through aria-sort');
  assert.match(filtering, /오름차순|ascending/);
  assert.match(filtering, /내림차순|descending/);
});

test('log table has a concise accessible caption for its contents and filter controls', () => {
  const table = markup.match(/<table[^>]*id="log-entries-grid"[^>]*>([\s\S]*?)<\/table>/)?.[1];
  assert.ok(table, 'log entries table exists');
  assert.match(table, /<caption class="visually-hidden">@[\s\S]*?Language\.T\("로그 항목 표[\s\S]*?필터[\s\S]*?<\/caption>/);
  assert.equal([...table.matchAll(/aria-label="@Language\.T\([^\n]+필터/g)].length, 8, 'each filter has a localized accessible name');
});

test('log result range is announced when filters or pagination change it', () => {
  assert.match(markup, /<div class="text-muted" role="status" aria-live="polite" aria-atomic="true">[\s\S]*?GetStartIndex\(resultCount\)[\s\S]*?GetEndIndex\(resultCount\)/);
});

test('filter controls do not create duplicate column headers', () => {
  const table = markup.match(/<table[^>]*id="log-entries-grid"[^>]*>([\s\S]*?)<\/table>/)?.[1];
  const filterRow = table?.match(/<tr class="table-filter-row">([\s\S]*?)<\/tr>/)?.[1];
  assert.ok(filterRow, 'filter row exists');
  assert.equal([...filterRow.matchAll(/<td\b/g)].length, 8, 'filter controls use ordinary table cells');
  assert.doesNotMatch(filterRow, /<th\b/, 'filter cells are not announced as additional column headers');
  assert.equal([...filterRow.matchAll(/aria-label=/g)].length, 8, 'each filter retains its accessible name');
});
