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

test('analysis report and history disclosures keep expanded state linked to persistent content', () => {
  const reportToggle = markup.match(/<button[^>]*@onclick="ToggleAnalysisReportCollapsed"[^>]*>/)?.[0];
  const reportContent = markup.match(/<div[^>]*id="analysis-inline-report-content"[^>]*>/)?.[0];
  const historyToggle = markup.match(/<button[^>]*@onclick="ToggleRecentReportsCollapsed"[^>]*>/)?.[0];
  const historyContent = markup.match(/<div[^>]*id="analysis-history-content"[^>]*>/)?.[0];

  assert.match(reportToggle ?? '', /aria-expanded="@\(!IsAnalysisReportCollapsed\)"/);
  assert.match(reportToggle ?? '', /aria-controls="analysis-inline-report-content"/);
  assert.match(reportContent ?? '', /hidden="@IsAnalysisReportCollapsed"/);
  assert.match(historyToggle ?? '', /aria-expanded="@\(!IsRecentReportsCollapsed\)"/);
  assert.match(historyToggle ?? '', /aria-controls="analysis-history-content"/);
  assert.match(historyContent ?? '', /hidden="@IsRecentReportsCollapsed"/);
  assert.equal([...markup.matchAll(/@onclick="ToggleAnalysisReportCollapsed"[^>]*aria-controls="analysis-inline-report-content"/g)].length, 2);
  assert.equal([...markup.matchAll(/@onclick="ToggleRecentReportsCollapsed"[^>]*aria-controls="analysis-history-content"/g)].length, 2);
});
