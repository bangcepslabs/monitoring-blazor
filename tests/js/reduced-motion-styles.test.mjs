import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const styles = await readFile(new URL('../../wwwroot/css/workspace.css', import.meta.url), 'utf8');

test('reduced-motion preference disables nonessential motion across the workspace', () => {
  const reducedMotionRule = styles.match(/@media\s*\(prefers-reduced-motion:\s*reduce\)\s*\{([\s\S]*?)\n\}/)?.[1];

  assert.ok(reducedMotionRule, 'workspace styles should handle prefers-reduced-motion');
  assert.match(reducedMotionRule, /animation-duration:\s*0\.01ms\s*!important/);
  assert.match(reducedMotionRule, /animation-iteration-count:\s*1\s*!important/);
  assert.match(reducedMotionRule, /transition-duration:\s*0\.01ms\s*!important/);
  assert.match(reducedMotionRule, /scroll-behavior:\s*auto\s*!important/);
});
