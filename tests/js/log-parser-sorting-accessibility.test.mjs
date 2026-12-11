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
