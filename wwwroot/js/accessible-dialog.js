(function () {
  const boundDialogs = new WeakSet();
  const closeCallback = "OnQuestionTemplateDialogClosedAsync";

  function bind(dialog, dotNetReference) {
    if (!dialog || boundDialogs.has(dialog)) {
      return;
    }

    boundDialogs.add(dialog);
    dialog.addEventListener("cancel", () => {
      void dotNetReference.invokeMethodAsync(closeCallback);
    });
    dialog.addEventListener("click", (event) => {
      if (event.target !== dialog || !dialog.open) {
        return;
      }

      dialog.close();
      void dotNetReference.invokeMethodAsync(closeCallback);
    });
  }

  function sync(dialog, isOpen) {
    if (!dialog) {
      return;
    }

    if (isOpen && !dialog.open) {
      dialog.showModal();
    } else if (!isOpen && dialog.open) {
      dialog.close();
    }
  }

  window.accessibleDialog = { bind, sync };
})();
