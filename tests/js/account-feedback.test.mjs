import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

for (const page of ['Account', 'AdminUsers']) {
  const markup = await readFile(new URL(`../../Components/Pages/${page}.razor`, import.meta.url), 'utf8');
  const feedback = markup.match(/<div[^>]*class="alert[^>]*>\s*@_message/)?.[0];

  test(`${page} success feedback is polite and errors are assertive`, () => {
    assert.ok(feedback, `${page} feedback exists`);
    assert.match(feedback, /role="@\(_isError \? "alert" : "status"\)"/);
    assert.match(feedback, /aria-live="@\(_isError \? "assertive" : "polite"\)"/);
  });
}
