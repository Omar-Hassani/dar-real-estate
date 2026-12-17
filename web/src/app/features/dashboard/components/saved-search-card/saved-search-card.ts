import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { InputTextModule } from 'primeng/inputtext';
import { SelectButtonModule } from 'primeng/selectbutton';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import { of, switchMap } from 'rxjs';
import { CityDto, NotificationFrequency, SavedSearchDto, UpdateSavedSearchRequest } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { filtersToParams, SearchFilters } from '../../../../shared/models/search-filters';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

/** Keys summarised as chips; any other active filter is counted as "+N more". */
const SUMMARISED = new Set(['offerType', 'rentPeriod', 'propertyTypeIds', 'governorateId', 'cityId', 'minPrice', 'maxPrice', 'currency',
  'minArea', 'maxArea', 'minBedrooms', 'q', 'sort', ...['page', 'pageSize', 'skip', 'hasOrigin']]);
/** Paging / computed fields the API echoes back inside saved filters — never part of a search URL. */
const NOT_FILTERS = new Set(['page', 'pageSize', 'skip', 'hasOrigin']);

/** A saved search: readable filter summary, open results, alerts on/off + frequency, rename, delete. */
@Component({
  selector: 're-saved-search-card',
  imports: [FormsModule, RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, InputTextModule, SelectButtonModule, ToggleSwitchModule, Icon],
  templateUrl: './saved-search-card.html',
  styleUrl: './saved-search-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SavedSearchCard {
  private readonly reference = inject(ReferenceDataService);
  private readonly transloco = inject(TranslocoService);
  private readonly currency = inject(CurrencyService);
  private readonly language = inject(LanguageService);

  readonly search = input.required<SavedSearchDto>();
  readonly busy = input(false);
  readonly update = output<UpdateSavedSearchRequest>();
  readonly remove = output<void>();

  protected readonly frequencies: NotificationFrequency[] = ['Instant', 'Daily', 'Weekly'];
  protected readonly editing = signal(false);
  protected readonly draftName = signal('');

  private readonly filters = computed(() => this.search().filters);

  private readonly cities = toSignal(
    toObservable(computed(() => this.filters().governorateId ?? null)).pipe(
      switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });

  /** URL params of the search page for these filters. */
  protected readonly queryParams = computed(() => {
    const clean = Object.fromEntries(Object.entries(this.filters()).filter(([k]) => !NOT_FILTERS.has(k)));
    return filtersToParams(clean as unknown as SearchFilters);
  });

  protected readonly chips = computed(() => {
    this.language.lang();
    const f = this.filters();
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const n = (v: number) => this.currency.number(v);
    const cur = f.currency === 'SYP' ? 'SYP' : 'USD';
    // Each amount is a bidi-isolated run, so "200 $ – 900 $" keeps its order inside Arabic text.
    const money = (v: number) => String.fromCharCode(0x2068) + this.currency.money(v, cur) + String.fromCharCode(0x2069);
    const chips: string[] = [];

    if (f.offerType) chips.push(t(`enums.OfferType.${f.offerType}`) + (f.rentPeriod ? ` · ${t(`enums.RentPeriod.${f.rentPeriod}`)}` : ''));
    const types = (f.propertyTypeIds ?? []).map(id => this.reference.propertyTypeName(id)).filter(Boolean);
    if (types.length) chips.push(types.join(this.language.lang() === 'ar' ? '، ' : ', '));

    const city = this.cities().find(c => c.id === f.cityId)?.name;
    const governorate = this.reference.governorates().find(g => g.id === f.governorateId)?.name;
    if (city || governorate) chips.push(city ?? governorate!);

    if (f.minPrice || f.maxPrice) {
      chips.push(f.minPrice && f.maxPrice
        ? t('dashboard.savedSearches.range', { from: money(f.minPrice), to: money(f.maxPrice) })
        : f.minPrice ? t('dashboard.savedSearches.from', { value: money(f.minPrice) })
          : t('dashboard.savedSearches.upTo', { value: money(f.maxPrice!) }));
    }
    if (f.minArea || f.maxArea) {
      chips.push(f.minArea && f.maxArea
        ? t('dashboard.savedSearches.areaRange', { from: n(f.minArea), to: n(f.maxArea) })
        : f.minArea ? t('dashboard.savedSearches.areaFrom', { value: n(f.minArea) }) : t('dashboard.savedSearches.areaUpTo', { value: n(f.maxArea!) }));
    }
    if (f.minBedrooms) chips.push(t('dashboard.savedSearches.bedrooms', { count: f.minBedrooms }));
    if (f.q) chips.push(`“${f.q}”`);

    const others = Object.entries(f).filter(([k, v]) =>
      !SUMMARISED.has(k) && v !== null && v !== undefined && v !== false && !(Array.isArray(v) && !v.length)).length;
    if (others) chips.push(t('dashboard.savedSearches.more', { count: others }));
    if (!chips.length) chips.push(t('dashboard.savedSearches.allListings'));
    return chips;
  });

  protected startRename(): void {
    this.draftName.set(this.search().name);
    this.editing.set(true);
  }

  protected saveName(): void {
    const name = this.draftName().trim();
    this.editing.set(false);
    if (name && name !== this.search().name) this.update.emit({ name: name.slice(0, 150) });
  }

  protected setNotifications(enabled: boolean): void {
    this.update.emit({ notificationsEnabled: enabled });
  }

  protected setFrequency(frequency: NotificationFrequency | null): void {
    if (frequency && frequency !== this.search().frequency) this.update.emit({ frequency });
  }
}
