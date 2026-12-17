import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { CheckboxModule } from 'primeng/checkbox';
import { InputNumberModule } from 'primeng/inputnumber';
import { InputTextModule } from 'primeng/inputtext';
import { MultiSelectModule } from 'primeng/multiselect';
import { SelectModule } from 'primeng/select';
import { SliderModule } from 'primeng/slider';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import {
  FINISHING_TYPES, FURNISHING_STATUSES, OFFER_TYPES, POWER_BACKUPS, RENT_PERIODS, WATER_SOURCES
} from '../../../core/api/models';
import { ReferenceDataService } from '../../../core/reference-data/reference-data.service';
import { countActiveFilters, SearchFilters } from '../../models/search-filters';
import { Icon } from '../../ui/icon/icon';
import { LocationSelector, LocationValue } from '../location-selector/location-selector';

/**
 * All search filters. Stateless toward the outside: receives [filters], emits (filtersChange) on every edit.
 * The parent decides when to apply (desktop: immediately; mobile bottom sheet: on "Show N results").
 * Frequent filters are always visible; Syrian-market and advanced filters sit under "More filters".
 */
@Component({
  selector: 're-filter-panel',
  imports: [FormsModule, TranslocoPipe, Icon, LocationSelector, SelectModule, MultiSelectModule, InputNumberModule,
    InputTextModule, SliderModule, CheckboxModule, ToggleSwitchModule],
  templateUrl: './filter-panel.html',
  styleUrl: './filter-panel.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class FilterPanel {
  protected readonly reference = inject(ReferenceDataService);

  readonly filters = input.required<SearchFilters>();
  readonly filtersChange = output<SearchFilters>();

  protected readonly showMore = signal(false);

  protected readonly offerTypes = OFFER_TYPES;
  protected readonly rentPeriods = RENT_PERIODS;
  protected readonly finishingTypes = FINISHING_TYPES;
  protected readonly furnishingStatuses = FURNISHING_STATUSES;
  protected readonly powerBackups = POWER_BACKUPS;
  protected readonly waterSources = WATER_SOURCES;
  protected readonly roomOptions = [1, 2, 3, 4, 5];
  protected readonly publishedOptions = [1, 3, 7, 30];

  protected readonly location = computed<LocationValue>(() => ({
    governorateId: this.filters().governorateId ?? null,
    cityId: this.filters().cityId ?? null,
    neighborhoodId: this.filters().neighborhoodIds?.[0] ?? null
  }));

  protected readonly activeCount = computed(() => countActiveFilters(this.filters()));
  /** Opens "More filters" automatically when one of its filters is already set (e.g. shared URL). */
  protected readonly moreOpen = computed(() => this.showMore() || this.hasAdvanced());

  protected set<K extends keyof SearchFilters>(key: K, value: SearchFilters[K]): void {
    const next: SearchFilters = { ...this.filters(), [key]: value };
    if (key === 'offerType' && value !== 'Rent') next.rentPeriod = null;
    this.filtersChange.emit(next);
  }

  protected setLocation(value: LocationValue): void {
    this.filtersChange.emit({
      ...this.filters(),
      governorateId: value.governorateId,
      cityId: value.cityId,
      neighborhoodIds: value.neighborhoodId ? [value.neighborhoodId] : []
    });
  }

  protected toggleIn<T>(key: 'propertyTypeIds' | 'amenityIds' | 'powerBackup' | 'waterSource' | 'ownershipTypeIds', value: T): void {
    const current = ((this.filters()[key] as T[] | undefined) ?? []);
    const next = current.includes(value) ? current.filter(v => v !== value) : [...current, value];
    this.set(key, next as never);
  }

  protected has<T>(key: 'propertyTypeIds' | 'amenityIds' | 'powerBackup' | 'waterSource', value: T): boolean {
    return ((this.filters()[key] as T[] | undefined) ?? []).includes(value);
  }

  protected clearAll(): void {
    const f = this.filters();
    this.filtersChange.emit({ offerType: f.offerType, sort: f.sort, currency: f.currency });
  }

  private hasAdvanced(): boolean {
    const f = this.filters();
    return !!(f.minFinishing || f.furnishing || f.ownershipTypeIds?.length || f.minElectricityHours || f.powerBackup?.length ||
      f.waterSource?.length || f.amenityIds?.length || f.isNegotiable || f.publishedWithinDays || f.onlyVerifiedAdvertisers);
  }
}
