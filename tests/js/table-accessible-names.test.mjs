import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

async function findRazorFiles(directory) {
  const entries = await readdir(directory, { withFileTypes: true });
  const nested = await Promise.all(entries.map(async (entry) => {
    const fullPath = path.join(directory, entry.name);
    if (entry.isDirectory()) return findRazorFiles(fullPath);
    return entry.name.endsWith('.razor') ? [fullPath] : [];
  }));
  return nested.flat();
}

test('data tables have an accessible name', async () => {
  const componentsDirectory = fileURLToPath(new URL('../../Components/', import.meta.url));
  const files = await findRazorFiles(componentsDirectory);
  const unnamedTables = [];

  for (const file of files) {
    const source = await readFile(file, 'utf8');
    for (const match of source.matchAll(/<table\b([^>]*)>([\s\S]*?)<\/table>/g)) {
      const [, attributes, body] = match;
      if (!/<thead\b|<th\b/.test(body)) continue;
      if (/\baria-label=|\baria-labelledby=/.test(attributes) || /<caption\b/.test(body)) continue;
      const line = source.slice(0, match.index).split(/\r?\n/).length;
      unnamedTables.push(`${path.basename(file)}:${line}`);
    }
  }

  assert.deepEqual(unnamedTables, [], `unnamed data tables: ${unnamedTables.join(', ')}`);
});
