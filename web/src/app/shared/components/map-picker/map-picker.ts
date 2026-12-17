import {
  afterNextRender, ChangeDetectionStrategy, Component, DestroyRef, ElementRef, forwardRef, inject, input, output, signal, viewChild
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { environment } from '../../../../environments/environment';
import { GeoPointDto } from '../../../core/api/models';
import { LatLng, MAP_PROVIDER, MapHandle } from '../../../core/maps/map-provider';
import { PlatformService } from '../../../core/services/platform.service';
import { Icon } from '../../ui/icon/icon';

/**
 * Draggable pin to set a property location (value: {lat, lng} | null).
 * "Use my location" uses the browser geolocation. Works with Reactive Forms.
 */
@Component({
  selector: 're-map-picker',
  imports: [TranslocoPipe, Icon],
  templateUrl: './map-picker.html',
  styleUrl: './map-picker.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => MapPicker), multi: true }]
})
export class MapPicker implements ControlValueAccessor {
  private readonly provider = inject(MAP_PROVIDER);
  private readonly platform = inject(PlatformService);
  private readonly container = viewChild.required<ElementRef<HTMLElement>>('map');

  /** Where to center when there is no value yet (e.g. the selected city's center). */
  readonly fallbackCenter = input<LatLng | null>(null);
  /** Emits after each move (the parent can resolve governorate/city from the point). */
  readonly picked = output<GeoPointDto>();

  protected readonly ready = signal(false);
  protected readonly locating = signal(false);
  protected readonly value = signal<GeoPointDto | null>(null);
  private handle?: MapHandle;
  private onChange: (v: GeoPointDto | null) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(async () => {
      const center = this.value() ?? this.fallbackCenter() ?? environment.map.defaultCenter;
      this.handle = await this.provider.create(this.container().nativeElement, { center, zoom: this.value() ? 16 : 13 });
      this.handle.enablePicker(this.value(), point => this.set(point));
      this.ready.set(true);
    });
    destroyRef.onDestroy(() => this.handle?.destroy());
  }

  /** Recenters (without setting a value) — used when the user selects a city in the form. */
  recenter(point: LatLng): void {
    if (!this.value()) this.handle?.setView(point, 14);
  }

  protected useMyLocation(): void {
    const geo = this.platform.window?.navigator.geolocation;
    if (!geo) return;
    this.locating.set(true);
    geo.getCurrentPosition(
      pos => {
        const point = { lat: round(pos.coords.latitude), lng: round(pos.coords.longitude) };
        this.handle?.setPicker(point);
        this.set(point);
        this.locating.set(false);
      },
      () => this.locating.set(false),
      { enableHighAccuracy: true, timeout: 10000 }
    );
  }

  private set(point: LatLng): void {
    this.value.set(point);
    this.onChange(point);
    this.onTouched();
    this.picked.emit(point);
  }

  writeValue(value: GeoPointDto | null): void {
    this.value.set(value);
    if (value && this.ready()) this.handle?.setPicker(value);
  }
  registerOnChange(fn: (v: GeoPointDto | null) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
}

const round = (v: number) => Math.round(v * 1e6) / 1e6;
