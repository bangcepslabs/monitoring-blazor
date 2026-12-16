import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';
import { readHomeCodeBehind } from './helpers/home-codebehind.mjs';

const markup = await readFile(new URL('../../Components/Pages/Home.razor', import.meta.url), 'utf8');
const codeBehind = await readHomeCodeBehind();
const layout = await readFile(new URL('../../Components/Layout/MainLayout.razor', import.meta.url), 'utf8');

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

test('dashboard chart view controls expose toggle state without pretending to be tabs', () => {
  const chartControls = markup.match(/<div class="dashboard-chart-tabs"[\s\S]*?<\/div>/)?.[0];

  assert.ok(chartControls, 'chart view controls should exist');
  assert.match(chartControls, /role="group" aria-label=/);
  assert.doesNotMatch(chartControls, /role="tab(?:list)?"/);
  assert.match(markup, /aria-pressed="@\(SelectedChartPanel == ChartPanel\.Network\)"/);
  assert.match(markup, /aria-pressed="@\(SelectedChartPanel == ChartPanel\.Resource\)"/);
});

test('Blazor error dismissal uses a keyboard-operable native button', () => {
  assert.match(layout, /<button type="button" class="dismiss" aria-label=/);
  assert.doesNotMatch(layout, /<span class="dismiss"/);
});

test('sidebar toggle exposes the state of its persistent sidebar target', () => {
  assert.match(layout, /id="sidebar"/);
  assert.match(layout, /class="sidebar-toggle desktop-sidebar-toggle"[^>]*aria-expanded="@\(!SidebarCollapsed\)" aria-controls="sidebar"/);
  assert.match(layout, /class="sidebar-toggle mobile-sidebar-toggle"[^>]*aria-expanded="@MobileSidebarOpen" aria-controls="sidebar"/);
  assert.match(layout, /bi-layout-sidebar-inset[^>]*aria-hidden="true"/);
});
