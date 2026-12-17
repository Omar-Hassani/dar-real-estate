import { afterNextRender, ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { debounceTime, of, Subject, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { CityDto, SavedSearchDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { FilterPanel } from '../../../../shared/components/filter-panel/filter-panel';
import { filtersToParams, SearchFilters } from '../../../../shared/models/search-filters';
import { PlatformService } from '../../../../core/services/platform.service';
import { MobileFilters } from '../../components/mobile-filters/mobile-filters';
import { ResultsList } from '../../components/results-list/results-list';
import { ResultsMap } from '../../components/results-map/results-map';
import { SaveSearchDialog } from '../../components/save-search-dialog/save-search-dialog';
import { SearchToolbar } from '../../components/search-toolbar/search-toolbar';
import { SearchStore } from '../../data-access/search.store';

/** Keys that make a search page worth indexing on its own (others are noindex to avoid thin duplicates). */
const INDEXABLE_KEYS = new Set(['offerType', 'propertyTypeIds', 'governorateId', 'cityId']);
/** Fields the API echoes in a saved search that are not filters. */
const NOT_FILTERS = new Set(['page', 'pageSize', 'skip', 'hasOrigin']);

@Component({
  selector: 're-search-page',
  imports: [SearchToolbar, FilterPanel, ResultsList, ResultsMap, MobileFilters, SaveSearchDialog],
  templateUrl: './search-page.html',
  styleUrl: './search-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [SearchStore]
})
export class SearchPage {
  protected readonly store = inject(SearchStore);
  private readonly route = inject(ActivatedRoute);
  private readonly reference = inject(ReferenceDataService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly currency = inject(CurrencyService);
  private readonly seo = inject(SeoService);
  private readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly platform = inject(PlatformService);

  protected readonly filtersOpen = signal(false);
  protected readonly saveOpen = signal(false);
  private readonly sidebarChanges = new Subject<SearchFilters>();

  /** Sidebar only in grid/list views; split and map views keep the width for results and map. */
  protected readonly sidebarVisible = computed(() => !this.store.showsMap());

  private readonly cities = toSignal(
    toObservable(computed(() => this.store.filters().governorateId ?? null)).pipe(
      switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });

  /** "شقق للإيجار في دمشق" / "Apartments for rent in Damascus" from the filters. */
  protected readonly title = computed(() => {
    this.language.lang();
    const f = this.store.filters();
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(`search.titles.${key}`, params);

    const typeName = f.propertyTypeIds?.length === 1 ? this.reference.propertyTypeName(f.propertyTypeIds[0]) : null;
    const what = typeName
      ? t(f.offerType === 'Sale' ? 'typeSale' : f.offerType === 'Rent' ? 'typeRent' : 'typeAny', { type: typeName })
      : t(f.offerType ?? 'base');

    const place = this.cities().find(c => c.id === f.cityId)?.name
      ?? this.reference.governorates().find(g => g.id === f.governorateId)?.name
      ?? null;
    return place ? t('in', { what, place }) : what;
  });

  constructor() {
    // URL → state (also runs during SSR, so the server renders the results of any shared link).
    this.route.queryParams.pipe(takeUntilDestroyed()).subscribe(params => {
      // ?savedSearch={id} (digest notifications / emails): load that search's filters, then continue as a normal search URL.
      if (params['savedSearch']) this.openSavedSearch(String(params['savedSearch']));
      else this.store.syncFromUrl(params);
    });

    // Desktop sidebar applies as you edit (debounced: one search for a burst of clicks / typing).
    this.sidebarChanges.pipe(debounceTime(400), takeUntilDestroyed()).subscribe(f => this.store.applyFilters(f));

    // Remembered view (grid / list / map / split) is a browser preference.
    afterNextRender(() => this.store.restoreView());

    effect(() => {
      const title = this.title();
      const total = this.store.totalCount();
      if (this.store.status() !== 'success') return;
      untracked(() => this.updateSeo(title, total));
    });
  }

  protected onSidebarChange(filters: SearchFilters): void {
    this.sidebarChanges.next(filters);
  }

  protected openSave(): void {
    if (this.auth.requireLogin()) this.saveOpen.set(true);
  }

  /**
   * Replaces ?savedSearch={id} with that search's own filter params (the normal, shareable search URL).
   * Saved searches are private: a visitor is sent to sign in and comes back here. Unknown id → plain search.
   */
  private openSavedSearch(id: string): void {
    if (!this.platform.isBrowser) {
      this.store.syncFromUrl({}); // the server renders a neutral page; the browser swaps in the filters
      return;
    }
    if (!this.auth.requireLogin()) return;
    this.api.get<SavedSearchDto[]>('saved-searches', undefined, { silent: true }).subscribe({
      next: list => {
        const saved = list.find(s => s.id === id);
        const filters = saved
          ? Object.fromEntries(Object.entries(saved.filters).filter(([k]) => !NOT_FILTERS.has(k))) as unknown as SearchFilters
          : null;
        void this.router.navigate([], { relativeTo: this.route, queryParams: filters ? filtersToParams(filters) : {}, replaceUrl: true });
      },
      error: () => void this.router.navigate([], { relativeTo: this.route, queryParams: {}, replaceUrl: true })
    });
  }

  private updateSeo(title: string, total: number): void {
    const f = this.store.filters();
    const simple = Object.entries(f).filter(([, v]) => v !== null && v !== undefined && v !== '' && !(Array.isArray(v) && !v.length));
    const indexable = simple.every(([k, v]) => INDEXABLE_KEYS.has(k) && (!Array.isArray(v) || v.length === 1));
    const query = simple.filter(([k]) => INDEXABLE_KEYS.has(k)).map(([k, v]) => `${k}=${Array.isArray(v) ? v[0] : v}`).join('&');

    this.seo.set({
      title,
      description: this.transloco.translate('search.seoDescription', { count: this.currency.number(total), what: title }),
      path: query ? `/search?${query}` : '/search',
      noIndex: !indexable || total === 0,
      image: this.store.items()[0]?.thumbnailUrl ?? null
    });
  }
}
