import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { CheckboxModule } from 'primeng/checkbox';
import { Bounds, MapMarker } from '../../../../core/maps/map-provider';
import { CurrencyService } from '../../../../core/services/currency.service';
import { MapView } from '../../../../shared/components/map-view/map-view';
import { Icon } from '../../../../shared/ui/icon/icon';
import { SearchStore } from '../../data-access/search.store';
import { MapPreview } from '../map-preview/map-preview';

/**
 * Results on the map: price markers (clustered), "update as the map moves", clear-area, and a preview
 * card for the tapped marker. Marker labels follow the chosen currency.
 */
@Component({
  selector: 're-results-map',
  imports: [FormsModule, TranslocoPipe, CheckboxModule, MapView, MapPreview, Icon],
  templateUrl: './results-map.html',
  styleUrl: './results-map.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ResultsMap {
  protected readonly store = inject(SearchStore);
  private readonly currency = inject(CurrencyService);

  protected readonly markers = computed<MapMarker[]>(() =>
    this.store.mapPoints().map(p => ({
      id: p.id,
      position: { lat: p.lat, lng: p.lng },
      label: this.currency.compact(p.price, p.currency, p.priceUsd),
      approximate: p.isApproximate
    })));

  /** Fit to the markers only when the URL has no area yet (once the user drives the map, keep their view). */
  protected readonly fitToMarkers = computed(() => !this.store.hasBounds());

  /** In split view the card list shows the selection; on the map-only view a preview card does. */
  protected readonly showPreview = computed(() => this.store.view() === 'map' && !!this.store.selectedId());

  protected onBounds(bounds: Bounds): void {
    this.store.setBounds(bounds);
  }

  protected onMarker(id: string): void {
    this.store.select(id);
    this.store.hover(id);
  }
}
