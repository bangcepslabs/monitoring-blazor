import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const card = await readFile(new URL('../../Components/DashboardHostCard.razor', import.meta.url), 'utf8');
const home = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const styles = await readFile(new URL('../../wwwroot/app.css', import.meta.url), 'utf8');

test('dashboard host cards expose selected and disabled state to assistive technology', () => {
  assert.match(card, /role="button"/);
  assert.match(card, /tabindex="@\(Host\.IsOnline \? "0" : "-1"\)"/);
  assert.match(card, /aria-disabled="@\(!Host\.IsOnline\)"/);
  assert.match(card, /aria-pressed="@IsSelected"/);
  assert.match(card, /private Task SelectAsync\(\) => Host\.IsOnline[\s\S]*?Task\.CompletedTask/);
  assert.match(card, /Host\.IsOnline && args\.Key is "Enter" or " "/);
  assert.match(styles, /\.host-card:not\(\[aria-disabled="true"\]\):hover/);
});

test('host switch controls expose the selected host and group membership', () => {
  assert.match(home, /dashboard-toolbar-hosts" role="group" aria-label=/);
  assert.match(home, /aria-pressed="@\(CurrentHost == host\.Info\.Hostname\)"/);
  assert.match(home, /class="row g-3 dashboard-host-grid" role="group" aria-label=/);
  assert.match(home, /IsSelected="@\(CurrentHost == host\.Info\.Hostname\)"/);
});
