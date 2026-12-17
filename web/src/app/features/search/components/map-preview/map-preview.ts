import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, map, of, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { ListingDetailsDto } from '../../../../core/api/models';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';
import { SearchStore } from '../../data-access/search.store';

/**
 * Card shown over the map when a marker is tapped. Uses the already-loaded result when available,
 * otherwise fetches the listing (markers can be outside the loaded result pages).
 */
@Component({
  selector: 're-map-preview',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon, PropertyCard, PriceDisplay],
  templateUrl: './map-preview.html',
  styleUrl: './map-preview.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MapPreview {
  private readonly api = inject(ApiService);
  private readonly store = inject(SearchStore);

  readonly listingId = input.required<string>();
  readonly closed = output<void>();

  protected readonly card = computed(() => this.store.items().find(i => i.id === this.listingId()) ?? null);

  protected readonly details = toSignal(
    toObservable(computed(() => (this.card() ? null : this.listingId()))).pipe(
      switchMap(id => (id
        ? this.api.get<ListingDetailsDto>(`listings/${id}`, undefined, { skipLoading: true, silent: true }).pipe(catchError(() => of(null)))
        : of(null))),
      map(d => d)
    ),
    { initialValue: null }
  );

  protected readonly detailsLink = computed(() => {
    const d = this.details();
    return d ? ['listings', `${d.referenceNumber}-${d.slug}`] : [];
  });
}
