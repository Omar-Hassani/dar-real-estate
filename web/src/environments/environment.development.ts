/**
 * Development values. Replaces environment.ts via angular.json fileReplacements,
 * so it must NOT import environment.ts (it would import itself).
 */
export const environment = {
  production: false,
  apiBaseUrl: '/api/v1',
  /**
   * Development: hubs connect straight to the API — the Angular dev-server proxy forwards each WebSocket upgrade twice
   * (the API accepts one, rejects the other with 409 and the socket drops). CORS allows this origin.
   */
  hubBaseUrl: 'http://localhost:5056',
  siteUrl: 'http://localhost:4200',
  map: {
    tileUrl: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png',
    attribution: '&copy; OpenStreetMap contributors',
    maxZoom: 19,
    defaultCenter: { lat: 33.5138, lng: 36.2765 },
    defaultZoom: 12
  },
  appId: 'dar'
};
