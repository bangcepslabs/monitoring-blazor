import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const card = await readFile(new URL('../../Components/DashboardHostCard.razor', import.meta.url), 'utf8');
const home = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const styles = await readFile(new URL('../../wwwroot/app.css', import.meta.url), 'utf8');

test('dashboard host cards use native button keyboard behavior and expose state', () => {
  assert.match(card, /<button\b[^>]*type="button"/);
  assert.match(card, /disabled="@\(!Host\.IsOnline\)"/);
  assert.match(card, /aria-disabled="@\(!Host\.IsOnline\)"/);
  assert.match(card, /aria-pressed="@IsSelected"/);
  assert.doesNotMatch(card, /role="button"|tabindex=|@onkeydown|HandleKeyDown/);
  const buttonContent = card.match(/<button\b[^>]*>([\s\S]*?)<\/button>/)?.[1];
  assert.ok(buttonContent, 'host card button content exists');
  assert.doesNotMatch(buttonContent, /<(?:div|p|h[1-6])\b/i, 'button contains only phrasing content');
  assert.match(styles, /\.host-card:not\(\[aria-disabled="true"\]\):hover/);
});

test('host switch controls expose the selected host and group membership', () => {
  assert.match(home, /dashboard-toolbar-hosts" role="group" aria-label=/);
  assert.match(home, /aria-pressed="@\(CurrentHost == host\.Info\.Hostname\)"/);
  assert.match(home, /class="row g-3 dashboard-host-grid" role="group" aria-label=/);
  assert.match(home, /IsSelected="@\(CurrentHost == host\.Info\.Hostname\)"/);
});
