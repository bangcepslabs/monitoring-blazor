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

test('every Razor POST form includes an antiforgery token', () => {
  const postForms = documents.flatMap(({ path, text }) => {
    const forms = [...text.matchAll(/<form\b[\s\S]*?<\/form>/gi)];
    return forms
      .filter(form => /\bmethod\s*=\s*["']post["']/i.test(form[0]))
      .map(form => ({ path, markup: form[0] }));
  });

  assert.ok(postForms.length > 0, 'POST forms were found');
  const missingTokens = postForms
    .filter(form => !/<AntiforgeryToken\s*\/?\s*>/i.test(form.markup))
    .map(form => form.path.pathname);

  assert.deepEqual(missingTokens, []);
});

test('links opening a new tab opt in to noopener', () => {
  const insecureLinks = documents.flatMap(({ path, text }) => {
    const anchors = [...text.matchAll(/<a\b[^>]*>/gi)];
    return anchors
      .filter(anchor => /\btarget\s*=\s*["']_blank["']/i.test(anchor[0]))
      .filter(anchor => !/\brel\s*=\s*["'][^"']*\bnoopener\b[^"']*["']/i.test(anchor[0]))
      .map(anchor => `${path.pathname}: ${anchor[0]}`);
  });

  assert.deepEqual(insecureLinks, []);
});
