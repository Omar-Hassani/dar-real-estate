/** Production defaults. Server-side values (API_URL, SITE_URL) come from process.env in server.ts. */
export const environment = {
  production: true,
  /** Browser calls go to the same origin (reverse proxy forwards /api to the .NET API). */
  apiBaseUrl: '/api/v1',
  /** SignalR hubs: same origin in production (the reverse proxy / SSR server forwards /hubs, including WebSocket upgrades). */
  hubBaseUrl: '',
  /** Public site origin, used for canonical / Open Graph URLs. */
  siteUrl: 'https://example.com',
  /** Map tiles: swap for MapTiler / Stadia in production (OSM public tiles are not for heavy traffic). */
  map: {
    tileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
    attribution: '&copy; OpenStreetMap contributors',
    maxZoom: 19,
    /** Damascus */
    defaultCenter: { lat: 33.5138, lng: 36.2765 },
    defaultZoom: 12
  },
  /** Brand name lives in i18n (app.name); this is only for non-translated places (manifest, logs). */
  appId: 'dar'
};
