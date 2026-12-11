import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/LogParser.razor', import.meta.url), 'utf8');
const toggle = markup.match(/<button[^>]*@onclick="ToggleFilters"[^>]*>/)?.[0];
const region = markup.match(/<div[^>]*id="log-filter-controls"[^>]*>/)?.[0];

test('filter disclosure exposes its expanded state and controls a persistent region', () => {
  assert.ok(toggle, 'filter toggle exists');
  assert.match(toggle, /aria-expanded="@\(!IsFiltersCollapsed\)"/);
  assert.match(toggle, /aria-controls="log-filter-controls"/);
  assert.ok(region, 'controlled filter region exists while collapsed or expanded');
  assert.match(region, /hidden="@IsFiltersCollapsed"/);
});
