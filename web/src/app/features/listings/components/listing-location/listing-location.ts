import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingDetailsDto } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { LatLng, MapMarker } from '../../../../core/maps/map-provider';
import { MapView } from '../../../../shared/components/map-view/map-view';
import { Icon } from '../../../../shared/ui/icon/icon';

/**
 * Address + map. When the advertiser hid the exact location the API returns a shifted point and
 * we draw an area circle instead of a pin (and no "directions" link).
 */
@Component({
  selector: 're-listing-location',
  imports: [TranslocoPipe, MapView, Icon],
  templateUrl: './listing-location.html',
  styleUrl: './listing-location.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ListingLocation {
  private readonly language = inject(LanguageService);

  readonly listing = input.required<ListingDetailsDto>();

  /** Radius matching the backend's location fuzzing, so the real place is inside the circle. */
  protected readonly approximateRadius = 600;

  protected readonly point = computed<LatLng | null>(() => this.listing().location ?? null);
  protected readonly approximate = computed(() => this.listing().isLocationApproximate);

  protected readonly markers = computed<MapMarker[]>(() => {
    const p = this.point();
    return p && !this.approximate() ? [{ id: this.listing().id, position: p }] : [];
  });

  protected readonly circle = computed(() => (this.approximate() ? this.point() : null));

  protected readonly address = computed(() => {
    const l = this.listing();
    const sep = this.language.lang() === 'ar' ? '، ' : ', ';
    const parts = [l.neighborhood?.name, l.city.name, l.city.name === l.governorate.name ? null : l.governorate.name];
    return parts.filter(Boolean).join(sep);
  });

  protected readonly directionsUrl = computed(() => {
    const p = this.point();
    return p && !this.approximate() ? `https://www.google.com/maps/dir/?api=1&destination=${p.lat},${p.lng}` : null;
  });
}
