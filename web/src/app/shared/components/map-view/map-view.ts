import {
  afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, effect, ElementRef, inject, input, output, signal, viewChild
} from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { environment } from '../../../../environments/environment';
import { LanguageService } from '../../../core/i18n/language.service';
import { Bounds, LatLng, MAP_PROVIDER, MapHandle, MapMarker } from '../../../core/maps/map-provider';

/**
 * Read-only map: listing markers (optionally clustered), an approximate-location circle, and bounds events.
 * The map library loads only in the browser, after first render (SSR outputs the placeholder).
 * Wrap usages in @defer (on viewport) so off-screen maps cost nothing.
 */
@Component({
  selector: 're-map-view',
  imports: [TranslocoPipe],
  templateUrl: './map-view.html',
  styleUrl: './map-view.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MapView {
  private readonly provider = inject(MAP_PROVIDER);
  private readonly language = inject(LanguageService);
  private readonly container = viewChild.required<ElementRef<HTMLElement>>('map');

  readonly markers = input<MapMarker[]>([]);
  readonly center = input<LatLng | null>(null);
  readonly zoom = input(environment.map.defaultZoom);
  readonly cluster = input(false);
  /** Draws a circle (approximate location) instead of a precise marker. */
  readonly circle = input<LatLng | null>(null);
  readonly circleRadius = input(500);
  readonly selectedId = input<string | null>(null);
  /** Fit the view to the markers whenever they change (disable when the user drives the bounds). */
  readonly fitToMarkers = input(true);
  readonly interactive = input(true);

  readonly boundsChange = output<Bounds>();
  readonly markerClick = output<string>();

  protected readonly ready = signal(false);
  private handle?: MapHandle;

  constructor() {
    const destroyRef = inject(DestroyRef);

    afterNextRender(async () => {
      const center = this.center() ?? this.circle() ?? this.markers()[0]?.position ?? environment.map.defaultCenter;
      this.handle = await this.provider.create(this.container().nativeElement, {
        center, zoom: this.zoom(), cluster: this.cluster(), interactive: this.interactive(), dir: this.language.dir()
      });
      this.handle.onMarkerClick(id => this.markerClick.emit(id));
      this.handle.onMoveEnd(bounds => this.boundsChange.emit(bounds));
      this.ready.set(true);
    });

    destroyRef.onDestroy(() => this.handle?.destroy());

    effect(() => {
      const markers = this.markers();
      if (!this.ready()) return;
      this.handle!.setMarkers(markers);
      if (this.fitToMarkers() && markers.length) this.handle!.fitBounds(markers.map(m => m.position));
    });

    effect(() => {
      const circle = this.circle();
      if (!this.ready()) return;
      this.handle!.setCircle(circle, this.circleRadius());
      if (circle) this.handle!.setView(circle, 15);
    });

    effect(() => {
      const id = this.selectedId();
      if (this.ready()) this.handle!.highlightMarker(id);
    });
  }

  /** For containers that change size (split view toggles). */
  invalidateSize(): void {
    this.handle?.invalidateSize();
  }
}
