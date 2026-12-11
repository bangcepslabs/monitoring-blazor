import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const markup = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const codeBehind = await readFile(new URL('../../Components/Pages/Home.razor.cs', import.meta.url), 'utf8');

test('alert summary cards use native links for navigation', () => {
  const cards = [...markup.matchAll(/<a\b([^>]*class="[^"]*metric-link-card[^"]*"[^>]*)>([\s\S]*?)<\/a>/g)];
  assert.equal(cards.length, 4, 'all alert summary cards are links');
  for (const [, attributes, body] of cards) {
    assert.match(attributes, /href="\/alerts\/history"/);
    assert.match(attributes, /aria-label=/, 'each link has a concise accessible name');
    assert.match(body, /metric-label/);
  }

  assert.doesNotMatch(markup, /role="button"[^>]*metric-link-card/);
  assert.doesNotMatch(codeBehind, /HandleMetricCardKeyDown/);
});
