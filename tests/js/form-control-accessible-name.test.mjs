import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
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

function hasAccessibleName(text, start, attributes) {
  if (/\baria-label(?:ledby)?\s*=/i.test(attributes)) return true;

  const id = attributes.match(/\bid\s*=\s*"([^"]+)"/i)?.[1];
  if (id && new RegExp(`<label\\b[^>]*\\bfor\\s*=\\s*"${id.replace(/[.*+?^${}()|[\\]\\]/g, '\\$&')}"`, 'i').test(text)) {
    return true;
  }

  const precedingMarkup = text.slice(0, start);
  return precedingMarkup.lastIndexOf('<label') > precedingMarkup.lastIndexOf('</label>');
}

test('every visible form control has an accessible name', () => {
  const controls = documents.flatMap(({ path, text }) => {
    const matches = [...text.matchAll(/<(input|select|textarea)\b(.*?)(?<![=])>/gis)];
    return matches
      .filter(match => !(match[1].toLowerCase() === 'input' && /\btype\s*=\s*"hidden"/i.test(match[2])))
      .map(match => ({ path, text, tag: match[0], attributes: match[2], index: match.index }));
  });

  assert.ok(controls.length > 0, 'form controls were found');
  const unnamed = controls.filter(control => !hasAccessibleName(control.text, control.index, control.attributes));
  assert.deepEqual(unnamed.map(({ path, tag }) => `${path.pathname}: ${tag}`), []);
});
