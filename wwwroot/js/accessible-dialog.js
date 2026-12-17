const boundDialogs = new WeakSet();
const closeCallback = "OnQuestionTemplateDialogClosedAsync";

export function bind(dialog, dotNetReference, callbackName = closeCallback) {
  if (!dialog || boundDialogs.has(dialog)) {
    return;
  }

  boundDialogs.add(dialog);
  dialog.addEventListener("cancel", () => {
    void dotNetReference.invokeMethodAsync(callbackName);
  });
  dialog.addEventListener("click", (event) => {
    if (event.target !== dialog || !dialog.open) {
      return;
    }

    dialog.close();
    void dotNetReference.invokeMethodAsync(callbackName);
  });
}

export function sync(dialog, isOpen) {
  if (!dialog) {
    return;
  }

  if (isOpen && !dialog.open) {
    dialog.showModal();
  } else if (!isOpen && dialog.open) {
    dialog.close();
  }
}
