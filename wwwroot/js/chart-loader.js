window.chartLoader = (() => {
  const chartUrl = "https://cdn.jsdelivr.net/npm/chart.js@4.4.7/dist/chart.umd.min.js";
  const zoomUrl = "https://cdn.jsdelivr.net/npm/chartjs-plugin-zoom@2.0.1/dist/chartjs-plugin-zoom.min.js";
  let chartPromise;
  let zoomPromise;

  function loadScript(url) {
    return new Promise((resolve, reject) => {
      const script = document.createElement("script");
      script.src = url;
      script.onload = resolve;
      script.onerror = () => reject(new Error(`Failed to load ${url}`));
      document.body.appendChild(script);
    });
  }

  async function load({ zoom = false } = {}) {
    if (!window.Chart) {
      chartPromise ??= loadScript(chartUrl).catch(error => {
        chartPromise = undefined;
        throw error;
      });
      await chartPromise;
    }

    if (zoom && !window.ChartZoom && !window.chartjsPluginZoom) {
      zoomPromise ??= loadScript(zoomUrl).catch(error => {
        zoomPromise = undefined;
        throw error;
      });
      try {
        await zoomPromise;
      } catch (error) {
        console.warn("Chart zoom controls are unavailable.", error);
      }
    }
  }

  return { load };
})();
