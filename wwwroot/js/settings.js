window.monitorSettings = (function () {
  const toastCleanup = new WeakMap();

  function get(key, fallback) {
    try {
      const raw = localStorage.getItem(key);
      if (raw === null || raw === undefined) return fallback;
      return JSON.parse(raw);
    } catch {
      return fallback;
    }
  }

  function set(key, value) {
    try {
      localStorage.setItem(key, JSON.stringify(value));
      window.dispatchEvent(new CustomEvent('monitor-settings-changed', {
        detail: { key, value }
      }));
    } catch {
      // ignore
    }
  }

  function watch(key, dotnetRef, methodName) {
    const handler = event => {
      if (!event || !event.detail || event.detail.key !== key) {
        return;
      }

      try {
        dotnetRef.invokeMethodAsync(methodName, event.detail.value);
      } catch {
        // ignore
      }
    };

    const registryKey = `monitor-settings-watch-${key}`;
    const previous = window[registryKey];
    if (previous) {
      window.removeEventListener('monitor-settings-changed', previous);
    }

    window[registryKey] = handler;
    window.addEventListener('monitor-settings-changed', handler);
  }

  function unwatch(key) {
    const registryKey = `monitor-settings-watch-${key}`;
    const handler = window[registryKey];
    if (handler) {
      window.removeEventListener('monitor-settings-changed', handler);
      delete window[registryKey];
    }
  }

  function scrollToSection(id) {
    try {
      const el = document.getElementById(id);
      if (!el) {
        return;
      }

      el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    } catch {
      // ignore
    }
  }

  function focusFirstSidebarLink() {
    document.querySelector('#sidebar a[href]')?.focus();
  }

  function focusMobileSidebarToggle() {
    document.querySelector('.mobile-sidebar-toggle')?.focus();
  }

  function focusMainContent() {
    document.querySelector('#main-content')?.focus();
  }

  function downloadText(fileName, content, contentType) {
    try {
      const blob = new Blob([content ?? ''], { type: contentType || 'text/plain;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = fileName || 'download.txt';
      document.body.appendChild(anchor);
      anchor.click();
      document.body.removeChild(anchor);
      URL.revokeObjectURL(url);
    } catch {
      // ignore
    }
  }

  async function copyText(content) {
    try {
      await navigator.clipboard.writeText(content ?? '');
      return true;
    } catch {
      return false;
    }
  }

  const activeRequests = new Map();
  const abortedRequests = new Set();

  function abortRequest(requestId) {
    if (!requestId) return;
    abortedRequests.add(requestId);
    activeRequests.get(requestId)?.abort();
    window.setTimeout(() => abortedRequests.delete(requestId), 60000);
  }

  async function getJson(url, requestId) {
    const controller = requestId ? new AbortController() : null;
    if (controller) activeRequests.set(requestId, controller);
    try {
      if (requestId && abortedRequests.has(requestId)) controller.abort();
      const response = await fetch(url, {
        credentials: 'same-origin',
        cache: 'no-store',
        signal: controller?.signal
      });
      return { ok: response.ok, status: response.status, body: await response.text() };
    } catch (error) {
      if (controller?.signal.aborted || error?.name === 'AbortError') {
        return { ok: false, status: 0, body: '' };
      }
      throw error;
    } finally {
      if (controller) {
        activeRequests.delete(requestId);
        abortedRequests.delete(requestId);
      }
    }
  }

  async function postJson(url, payload, requestId) {
    const controller = requestId ? new AbortController() : null;
    if (controller) activeRequests.set(requestId, controller);
    try {
      if (requestId && abortedRequests.has(requestId)) controller.abort();
      const response = await fetch(url, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload ?? {}),
        signal: controller?.signal
      });

      return {
        ok: response.ok,
        status: response.status,
        body: await response.text()
      };
    } finally {
      if (controller) activeRequests.delete(requestId);
    }
  }

  function showToast(message, kind) {
    if (!message) return;

    const tone = kind === 'danger' ? 'danger' : kind === 'warning' ? 'warning' : 'success';
    let container = document.getElementById('ops-toast-region');
    if (!container) {
      container = document.createElement('div');
      container.id = 'ops-toast-region';
      container.className = 'ops-toast-region';
      document.body.appendChild(container);
    }

    while (container.children.length >= 5) {
      removeToast(container.firstElementChild);
    }

    const toast = document.createElement('div');
    toast.className = `ops-toast ops-toast--${tone}`;
    toast.setAttribute('role', tone === 'danger' ? 'alert' : 'status');
    toast.setAttribute('aria-atomic', 'true');
    const icon = document.createElement('span');
    icon.className = 'ops-toast__icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.textContent = tone === 'success' ? '\u2713' : '!';

    const messageElement = document.createElement('span');
    messageElement.className = 'ops-toast__message';
    messageElement.textContent = message;

    const closeButton = document.createElement('button');
    closeButton.type = 'button';
    closeButton.className = 'ops-toast__close';
    closeButton.textContent = '\u00d7';
    closeButton.setAttribute('aria-label', document.documentElement.lang === 'ko' ? '알림 닫기' : 'Dismiss notification');
    toast.append(icon, messageElement, closeButton);

    let remainingMs = 4200;
    let dismissTimer = null;
    let timerStartedAt = 0;
    let removalTimer = null;
    const pauseDismiss = () => {
      if (dismissTimer === null) return;
      window.clearTimeout(dismissTimer);
      dismissTimer = null;
      remainingMs = Math.max(0, remainingMs - (Date.now() - timerStartedAt));
    };
    const dismiss = () => {
      if (!toast.isConnected || toast.classList.contains('ops-toast--leaving')) return;
      toast.classList.add('ops-toast--leaving');
      removalTimer = window.setTimeout(() => removeToast(toast), 180);
    };
    const resumeDismiss = () => {
      if (tone === 'danger' || dismissTimer !== null || remainingMs <= 0 || !toast.isConnected) return;
      timerStartedAt = Date.now();
      dismissTimer = window.setTimeout(dismiss, remainingMs);
    };
    toastCleanup.set(toast, () => {
      if (dismissTimer !== null) window.clearTimeout(dismissTimer);
      if (removalTimer !== null) window.clearTimeout(removalTimer);
      toast.remove();
    });
    toast.addEventListener('pointerenter', pauseDismiss);
    toast.addEventListener('pointerleave', () => {
      if (!toast.contains(document.activeElement)) resumeDismiss();
    });
    toast.addEventListener('focusin', pauseDismiss);
    toast.addEventListener('focusout', event => {
      if (!toast.contains(event.relatedTarget) && !toast.matches(':hover')) resumeDismiss();
    });
    closeButton.addEventListener('click', () => removeToast(toast));
    container.appendChild(toast);
    resumeDismiss();
  }

  function removeToast(toast) {
    if (!toast) return;
    const cleanup = toastCleanup.get(toast);
    if (cleanup) cleanup();
    else toast.remove();
  }

  return { get, set, watch, unwatch, scrollToSection, focusFirstSidebarLink, focusMobileSidebarToggle, focusMainContent, downloadText, copyText, getJson, postJson, abortRequest, showToast };
})();
