import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';
import test from 'node:test';

const source = await readFile(new URL('../../wwwroot/js/log-parser-columns.js', import.meta.url), 'utf8');

function createResizerHarness(initialWidth = 120) {
  const listeners = new Map();
  const attributes = new Map();
  const targetColumn = {
    dataset: { column: 'date' },
    style: {},
    getBoundingClientRect: () => ({ width: Number.parseFloat(targetColumn.style.width) || initialWidth })
  };
  const resizer = {
    dataset: { column: 'date' },
    classList: { add() {}, remove() {} },
    addEventListener: (name, listener) => listeners.set(name, listener),
    setAttribute: (name, value) => attributes.set(name, value),
    getAttribute: (name) => attributes.get(name),
    dispatch: (event) => listeners.get(event.type)?.(event)
  };
  const table = {
    querySelector: () => targetColumn,
    querySelectorAll: (selector) => selector === 'colgroup col[data-column]' ? [targetColumn] : [resizer]
  };
  const saved = new Map();
  const window = {
    localStorage: {
      getItem: (key) => saved.get(key) ?? null,
      setItem: (key, value) => saved.set(key, value),
      removeItem: (key) => saved.delete(key)
    }
  };
  runInNewContext(source, { window, document: { querySelector: () => table } });
  window.logParserColumns.init('#table', 'column-widths');
  return { resizer, targetColumn, attributes, saved };
}

test('keyboard arrows resize a column and persist the accessible value', () => {
  const { resizer, targetColumn, attributes, saved } = createResizerHarness();
  let defaultPrevented = false;
  resizer.dispatch({
    type: 'keydown',
    key: 'ArrowRight',
    shiftKey: false,
    preventDefault: () => { defaultPrevented = true; },
    stopPropagation() {}
  });

  assert.equal(targetColumn.style.width, '128px');
  assert.equal(attributes.get('aria-valuenow'), '128');
  assert.equal(saved.get('column-widths'), '{"date":128}');
  assert.equal(defaultPrevented, true);
});

test('Home and End clamp the column to its supported width range', () => {
  const { resizer, targetColumn, attributes } = createResizerHarness();
  const press = (key) => resizer.dispatch({ type: 'keydown', key, preventDefault() {}, stopPropagation() {} });

  press('Home');
  assert.equal(targetColumn.style.width, '72px');
  assert.equal(attributes.get('aria-valuenow'), '72');
  press('End');
  assert.equal(targetColumn.style.width, '720px');
  assert.equal(attributes.get('aria-valuenow'), '720');
});
