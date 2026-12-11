window.chartLoader = (() => {
  const chartUrl = new URL("lib/chartjs/chart.umd.js?v=4.4.7", document.baseURI).href;
  let chartPromise;

  function loadScript(url) {
    return new Promise((resolve, reject) => {
      const script = document.createElement("script");
      script.src = url;
      script.onload = resolve;
      script.onerror = () => reject(new Error(`Failed to load ${url}`));
      document.body.appendChild(script);
    });
  }

  async function load() {
    if (!window.Chart) {
      chartPromise ??= loadScript(chartUrl).catch(error => {
        chartPromise = undefined;
        throw error;
      });
      await chartPromise;
    }
  }

  return { load };
})();
