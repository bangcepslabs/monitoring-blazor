(function () {
  const minWidth = 72;
  const maxWidth = 720;

  function loadState(storageKey) {
    try {
      const raw = window.localStorage.getItem(storageKey);
      return raw ? JSON.parse(raw) : {};
    } catch {
      return {};
    }
  }

  function saveState(storageKey, state) {
    try {
      window.localStorage.setItem(storageKey, JSON.stringify(state));
    } catch {
      // ignore storage failures
    }
  }

  function getColumns(table) {
    return Array.from(table.querySelectorAll("colgroup col[data-column]"));
  }

  function applyWidths(table, state) {
    getColumns(table).forEach((col) => {
      const key = col.dataset.column;
      const width = state[key];
      if (typeof width === "number" && Number.isFinite(width)) {
        col.style.width = `${Math.min(maxWidth, Math.max(minWidth, width))}px`;
      }
    });
  }

  function clampWidth(width) {
    return Math.min(maxWidth, Math.max(minWidth, Math.round(width)));
  }

  function bindResizer(table, resizer, storageKey, state) {
    if (resizer.dataset.bound === "true") {
      return;
    }

    const columnKey = resizer.dataset.column;
    const targetCol = table.querySelector(`col[data-column='${columnKey}']`);
    if (!targetCol) {
      return;
    }

    resizer.dataset.bound = "true";
    resizer.setAttribute("aria-valuemin", String(minWidth));
    resizer.setAttribute("aria-valuemax", String(maxWidth));

    const getCurrentWidth = () => clampWidth(targetCol.getBoundingClientRect().width);
    const setWidth = (width, persist = false) => {
      const nextWidth = clampWidth(width);
      targetCol.style.width = `${nextWidth}px`;
      resizer.setAttribute("aria-valuenow", String(nextWidth));
      state[columnKey] = nextWidth;
      if (persist) {
        saveState(storageKey, state);
      }
    };

    setWidth(getCurrentWidth());

    resizer.addEventListener("keydown", (event) => {
      const step = event.shiftKey ? 32 : 8;
      let nextWidth;
      if (event.key === "ArrowLeft") {
        nextWidth = getCurrentWidth() - step;
      } else if (event.key === "ArrowRight") {
        nextWidth = getCurrentWidth() + step;
      } else if (event.key === "Home") {
        nextWidth = minWidth;
      } else if (event.key === "End") {
        nextWidth = maxWidth;
      } else {
        return;
      }

      event.preventDefault();
      event.stopPropagation();
      setWidth(nextWidth, true);
    });

    resizer.addEventListener("pointerdown", (event) => {
      if (event.button !== 0) {
        return;
      }

      event.preventDefault();
      event.stopPropagation();

      const startX = event.clientX;
      const startWidth = targetCol.getBoundingClientRect().width;
      const pointerId = event.pointerId;
      resizer.classList.add("is-resizing");

      const onMove = (moveEvent) => {
        if (moveEvent.pointerId !== pointerId) {
          return;
        }

        setWidth(startWidth + (moveEvent.clientX - startX));
      };

      const onUp = (upEvent) => {
        if (upEvent.pointerId !== pointerId) {
          return;
        }

        resizer.classList.remove("is-resizing");
        saveState(storageKey, state);
        window.removeEventListener("pointermove", onMove);
        window.removeEventListener("pointerup", onUp);
        window.removeEventListener("pointercancel", onUp);
      };

      window.addEventListener("pointermove", onMove);
      window.addEventListener("pointerup", onUp);
      window.addEventListener("pointercancel", onUp);
    });
  }

  window.logParserColumns = {
    init: function (selector, storageKey) {
      const table = document.querySelector(selector);
      if (!table) {
        return;
      }

      const state = loadState(storageKey);
      applyWidths(table, state);

      table.querySelectorAll(".column-resizer[data-column]").forEach((resizer) => {
        bindResizer(table, resizer, storageKey, state);
      });
    },

    reset: function (selector, storageKey) {
      const table = document.querySelector(selector);
      if (!table) {
        return;
      }

      getColumns(table).forEach((col) => {
        col.style.removeProperty("width");
      });

      try {
        window.localStorage.removeItem(storageKey);
      } catch {
        // ignore storage failures
      }
    }
  };
})();
