import { InjectionToken } from '@angular/core';

/**
 * Map abstraction: components talk to this interface only. Leaflet + OpenStreetMap is the default
 * implementation; Google Maps (or MapLibre) can be added later as another provider without touching components.
 */
export interface LatLng { lat: number; lng: number }

export interface Bounds { minLat: number; minLng: number; maxLat: number; maxLng: number }

export interface MapMarker {
  id: string;
  position: LatLng;
  /** Short label drawn on the marker (e.g. "85K $"). */
  label?: string;
  approximate?: boolean;
  highlighted?: boolean;
}

export interface MapOptions {
  center: LatLng;
  zoom: number;
  interactive?: boolean;
  /** Cluster nearby markers (search results). */
  cluster?: boolean;
  dir?: 'rtl' | 'ltr';
}

export interface MapHandle {
  setView(center: LatLng, zoom?: number): void;
  fitBounds(points: LatLng[], maxZoom?: number): void;
  getBounds(): Bounds;
  setMarkers(markers: MapMarker[]): void;
  highlightMarker(id: string | null): void;
  onMarkerClick(handler: (id: string) => void): void;
  /** Fires after the user pans/zooms (debounced by the provider). */
  onMoveEnd(handler: (bounds: Bounds, zoom: number) => void): void;
  /** Circle used for approximate locations. */
  setCircle(center: LatLng | null, radiusMeters?: number): void;
  /** Draggable pin for picking a location; reports every move. */
  enablePicker(initial: LatLng | null, onChange: (point: LatLng) => void): void;
  setPicker(point: LatLng): void;
  invalidateSize(): void;
  destroy(): void;
}

export interface MapProvider {
  create(element: HTMLElement, options: MapOptions): Promise<MapHandle>;
}

export const MAP_PROVIDER = new InjectionToken<MapProvider>('MAP_PROVIDER');
