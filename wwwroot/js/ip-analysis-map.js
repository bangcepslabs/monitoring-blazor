const leafletAssetBaseUrl = new URL("lib/leaflet/", document.baseURI);
const leafletCssUrl = new URL("leaflet.css?v=1.9.4", leafletAssetBaseUrl).href;
const leafletScriptUrl = new URL("leaflet.js?v=1.9.4", leafletAssetBaseUrl).href;
const maps = new Map();
let leafletLoad;

function ensureLeafletLoaded() {
  if (window.L) return Promise.resolve();
  if (leafletLoad) return leafletLoad;

  const stylesheet = new Promise((resolve, reject) => {
    const existing = document.querySelector('link[data-leaflet="true"]');
    if (existing?.sheet) return resolve();

    const link = existing ?? document.createElement("link");
    link.rel = "stylesheet";
    link.href = leafletCssUrl;
    link.dataset.leaflet = "true";
    link.onload = resolve;
    link.onerror = () => reject(new Error("The map styles could not be loaded."));
    if (!existing) document.head.appendChild(link);
  });

  const script = new Promise((resolve, reject) => {
    const element = document.createElement("script");
    element.src = leafletScriptUrl;
    element.dataset.leaflet = "true";
    element.onload = resolve;
    element.onerror = () => reject(new Error("The map library could not be loaded."));
    document.body.appendChild(element);
  });

  leafletLoad = Promise.all([stylesheet, script]).catch(error => {
    leafletLoad = undefined;
    throw error;
  });
  return leafletLoad;
}

export async function setupMap(elementId, latitude, longitude) {
  await ensureLeafletLoaded();

  const element = document.getElementById(elementId);
  if (!element) return;

  maps.get(elementId)?.remove();
  const map = window.L.map(element).setView([latitude, longitude], 13);
  window.L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
    attribution: '&copy; <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">OpenStreetMap contributors</a>'
  }).addTo(map);
  window.L.marker([latitude, longitude]).addTo(map);
  maps.set(elementId, map);
}

export function removeMap(elementId) {
  maps.get(elementId)?.remove();
  maps.delete(elementId);
}
