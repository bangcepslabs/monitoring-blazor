import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import test from 'node:test';

async function findRazorFiles(directory) {
  const entries = await readdir(directory, { withFileTypes: true });
  const nested = await Promise.all(entries.map(async entry => {
    const path = new URL(`${entry.name}${entry.isDirectory() ? '/' : ''}`, directory);
    if (entry.isDirectory()) return findRazorFiles(path);
    return entry.name.endsWith('.razor') ? [path] : [];
  }));
  return nested.flat();
}

const razorFiles = await findRazorFiles(new URL('../../Components/', import.meta.url));
const documents = await Promise.all(razorFiles.map(async path => ({ path, text: await readFile(path, 'utf8') })));
const allMarkup = documents.map(document => document.text).join('\n');

test('every expanded-state disclosure references an existing content id', () => {
  const controls = documents.flatMap(({ path, text }) => text.split(/\r?\n/)
    .map((line, index) => ({ path, line, number: index + 1 }))
    .filter(item => item.line.includes('aria-expanded=')));

  assert.ok(controls.length > 0, 'disclosure controls were found');
  for (const control of controls) {
    const controlledId = control.line.match(/aria-controls="([^"]+)"/)?.[1];
    assert.ok(controlledId, `${control.path.pathname}:${control.number} needs aria-controls`);
    assert.match(allMarkup, new RegExp(`\\bid="${controlledId}"`), `${controlledId} needs a matching target id`);
  }
});
