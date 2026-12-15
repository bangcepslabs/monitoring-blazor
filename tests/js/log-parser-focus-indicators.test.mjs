import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const componentStyles = await readFile(new URL('../../Components/Pages/LogParser.razor.css', import.meta.url), 'utf8');
const globalStyles = await readFile(new URL('../../wwwroot/app.css', import.meta.url), 'utf8');

test('log analysis selectable items keep the shared keyboard focus outline', () => {
  for (const selector of ['.question-template-item:focus-visible', '.analysis-history-item:focus-visible']) {
    const escapedSelector = selector.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    const rule = componentStyles.match(new RegExp(`${escapedSelector}[^\\{]*\\{([^}]*)\\}`))?.[1];

    assert.ok(rule, `${selector} should have a focus-visible rule`);
    assert.doesNotMatch(rule, /outline\s*:\s*none/i);
  }

  assert.match(globalStyles, /:focus-visible\s*\{[^}]*outline:\s*2px solid var\(--accent\)/s);
});
