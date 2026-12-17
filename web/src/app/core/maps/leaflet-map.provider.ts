import { Injectable } from '@angular/core';
import type * as Leaflet from 'leaflet';
import { environment } from '../../../environments/environment';
import { Bounds, LatLng, MapHandle, MapMarker, MapOptions, MapProvider } from './map-provider';

type L = typeof Leaflet;

/**
 * Leaflet + OpenStreetMap implementation. Leaflet touches `window`, so it is imported dynamically
 * (browser only, and only on pages that show a map → smaller initial bundle).
 * Markers are price "pills" (DivIcon): no image assets, readable at a glance.
 */
@Injectable({ providedIn: 'root' })
export class LeafletMapProvider implements MapProvider {
  private leaflet?: Promise<L>;

  async create(element: HTMLElement, options: MapOptions): Promise<MapHandle> {
    const L = await this.load(options.cluster ?? false);
    const map = L.map(element, {
      center: [options.center.lat, options.center.lng],
      zoom: options.zoom,
      zoomControl: options.interactive !== false,
      dragging: options.interactive !== false,
      scrollWheelZoom: false,
      attributionControl: true
    });
    L.tileLayer(environment.map.tileUrl, { maxZoom: environment.map.maxZoom, attribution: environment.map.attribution }).addTo(map);
    return new LeafletMapHandle(L, map, options);
  }

  private load(withCluster: boolean): Promise<L> {
    this.leaflet ??= import('leaflet').then(m => (m.default ?? m) as L);
    return this.leaflet.then(async L => {
      if (withCluster && !(L as unknown as { markerClusterGroup?: unknown }).markerClusterGroup) {
        (window as unknown as { L: L }).L = L; // the cluster plugin extends the global L
        await import('leaflet.markercluster');
      }
      return L;
    });
  }
}

class LeafletMapHandle implements MapHandle {
  private readonly layer: Leaflet.LayerGroup;
  private readonly markers = new Map<string, Leaflet.Marker>();
  private clickHandler?: (id: string) => void;
  private circle?: Leaflet.Circle;
  private picker?: Leaflet.Marker;
  private moveTimer?: ReturnType<typeof setTimeout>;
  /** Set while the code (not the user) moves the map. */
  private programmatic = false;
  private programmaticTimer?: ReturnType<typeof setTimeout>;

  constructor(private readonly L: L, private readonly map: Leaflet.Map, options: MapOptions) {
    const clusterFactory = (L as unknown as { markerClusterGroup?: (o: object) => Leaflet.LayerGroup }).markerClusterGroup;
    this.layer = options.cluster && clusterFactory
      ? clusterFactory({ showCoverageOnHover: false, maxClusterRadius: 50, chunkedLoading: true })
      : L.layerGroup();
    this.layer.addTo(map);
  }

  setView(center: LatLng, zoom?: number): void {
    this.markProgrammatic();
    this.map.setView([center.lat, center.lng], zoom ?? this.map.getZoom());
  }

  fitBounds(points: LatLng[], maxZoom = 15): void {
    if (points.length === 0) return;
    if (points.length === 1) { this.setView(points[0], maxZoom); return; }
    this.markProgrammatic();
    this.map.fitBounds(this.L.latLngBounds(points.map(p => [p.lat, p.lng] as [number, number])), { padding: [32, 32], maxZoom });
  }

  getBounds(): Bounds {
    const b = this.map.getBounds();
    return { minLat: b.getSouth(), minLng: b.getWest(), maxLat: b.getNorth(), maxLng: b.getEast() };
  }

  setMarkers(items: MapMarker[]): void {
    this.layer.clearLayers();
    this.markers.clear();
    for (const item of items) {
      // Only labelled markers (search results) are focusable buttons; a lone pin on a details page is decorative.
      const marker = this.L.marker([item.position.lat, item.position.lng], { icon: this.icon(item), keyboard: !!item.label, title: item.label ?? '' });
      marker.on('click', () => this.clickHandler?.(item.id));
      this.markers.set(item.id, marker);
      this.layer.addLayer(marker);
    }
  }

  highlightMarker(id: string | null): void {
    for (const [key, marker] of this.markers) {
      marker.getElement()?.classList.toggle('map-pill--active', key === id);
      if (key === id) marker.setZIndexOffset(1000); else marker.setZIndexOffset(0);
    }
  }

  onMarkerClick(handler: (id: string) => void): void {
    this.clickHandler = handler;
  }

  /** A no-op move fires no moveend: reset the flag anyway so the next user move is not swallowed. */
  private markProgrammatic(): void {
    this.programmatic = true;
    clearTimeout(this.programmaticTimer);
    this.programmaticTimer = setTimeout(() => (this.programmatic = false), 1000);
  }

  /** Only user-driven moves (drag / zoom) are reported; setView/fitBounds would otherwise loop with search refreshes. */
  onMoveEnd(handler: (bounds: Bounds, zoom: number) => void): void {
    this.map.on('moveend', () => {
      if (this.programmatic) { this.programmatic = false; return; }
      clearTimeout(this.moveTimer);
      this.moveTimer = setTimeout(() => handler(this.getBounds(), this.map.getZoom()), 350);
    });
  }

  setCircle(center: LatLng | null, radiusMeters = 500): void {
    this.circle?.remove();
    this.circle = undefined;
    if (!center) return;
    const color = getComputedStyle(document.documentElement).getPropertyValue('--primary').trim() || '#0e6b63';
    this.circle = this.L.circle([center.lat, center.lng], { radius: radiusMeters, color, fillColor: color, fillOpacity: 0.15, weight: 2 }).addTo(this.map);
  }

  enablePicker(initial: LatLng | null, onChange: (point: LatLng) => void): void {
    const start = initial ?? { lat: this.map.getCenter().lat, lng: this.map.getCenter().lng };
    const icon = this.L.divIcon({ className: 'map-pin', html: '<span class="map-pin__dot"></span>', iconSize: [28, 40], iconAnchor: [14, 40] });
    this.picker = this.L.marker([start.lat, start.lng], { draggable: true, icon, autoPan: true }).addTo(this.map);
    this.picker.on('dragend', () => {
      const p = this.picker!.getLatLng();
      onChange({ lat: round(p.lat), lng: round(p.lng) });
    });
    this.map.on('click', (e: Leaflet.LeafletMouseEvent) => {
      this.picker!.setLatLng(e.latlng);
      onChange({ lat: round(e.latlng.lat), lng: round(e.latlng.lng) });
    });
  }

  setPicker(point: LatLng): void {
    this.picker?.setLatLng([point.lat, point.lng]);
    this.map.panTo([point.lat, point.lng]);
  }

  invalidateSize(): void {
    this.map.invalidateSize();
  }

  destroy(): void {
    clearTimeout(this.moveTimer);
    this.map.remove();
  }

  private icon(item: MapMarker): Leaflet.DivIcon {
    const classes = ['map-pill', item.approximate ? 'map-pill--approx' : '', item.highlighted ? 'map-pill--active' : ''].join(' ');
    const label = (item.label ?? '').replace(/[<>&"]/g, '');
    return this.L.divIcon({ className: '', html: `<span class="${classes}">${label}</span>`, iconSize: undefined });
  }
}

const round = (v: number) => Math.round(v * 1e6) / 1e6;
