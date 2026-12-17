import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';
import test from 'node:test';

const source = (await readFile(new URL('../../wwwroot/js/accessible-dialog.js', import.meta.url), 'utf8').catch(() => ''))
  .replace(/^export function /gm, 'function ');

function createDialogHarness() {
  const listeners = new Map();
  const dialog = {
    open: false,
    addEventListener: (name, listener) => listeners.set(name, listener),
    showModal() { this.open = true; },
    close() { this.open = false; },
    dispatch: (name, event) => listeners.get(name)?.(event)
  };
  const closeRequests = [];
  const window = {};
  runInNewContext(`${source}\nwindow.accessibleDialog = { bind, sync };`, { window });
  return {
    dialog,
    window,
    closeRequests,
    dotNet: { invokeMethodAsync: (methodName) => { closeRequests.push(methodName); return Promise.resolve(); } }
  };
}

test('native question-template dialog opens and closes through its modal API', () => {
  const { dialog, window } = createDialogHarness();
  assert.ok(window.accessibleDialog, 'dialog accessibility behavior is installed');

  window.accessibleDialog.sync(dialog, true);
  assert.equal(dialog.open, true);
  window.accessibleDialog.sync(dialog, false);
  assert.equal(dialog.open, false);
});

test('Escape requests a state change so Blazor can close the dialog', () => {
  const { dialog, window, dotNet, closeRequests } = createDialogHarness();
  assert.ok(window.accessibleDialog, 'dialog accessibility behavior is installed');
  window.accessibleDialog.bind(dialog, dotNet);

  dialog.dispatch('cancel', {});

  assert.deepEqual(closeRequests, ['OnQuestionTemplateDialogClosedAsync']);
});

test('dialog bindings can call a page-specific close callback', () => {
  const { dialog, window, dotNet, closeRequests } = createDialogHarness();
  assert.ok(window.accessibleDialog, 'dialog accessibility behavior is installed');
  window.accessibleDialog.bind(dialog, dotNet, 'OnSqlAccessDialogClosedAsync');

  dialog.dispatch('cancel', {});

  assert.deepEqual(closeRequests, ['OnSqlAccessDialogClosedAsync']);
});

test('backdrop clicks close the dialog but clicks inside the content do not', () => {
  const { dialog, window, dotNet, closeRequests } = createDialogHarness();
  assert.ok(window.accessibleDialog, 'dialog accessibility behavior is installed');
  window.accessibleDialog.bind(dialog, dotNet);
  window.accessibleDialog.sync(dialog, true);
  const content = {};

  dialog.dispatch('click', { target: content });
  assert.deepEqual(closeRequests, []);

  dialog.dispatch('click', { target: dialog });
  assert.equal(dialog.open, false);
  assert.deepEqual(closeRequests, ['OnQuestionTemplateDialogClosedAsync']);
});
