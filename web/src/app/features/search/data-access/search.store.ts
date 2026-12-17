import { computed, inject } from '@angular/core';
import { ActivatedRoute, Params, Router } from '@angular/router';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { catchError, EMPTY, exhaustMap, filter, pipe, switchMap, tap } from 'rxjs';
import { ApiService } from '../../../core/api/api.service';
import { ListingCardDto, MapPointsResult, MapPointDto, PagedResult } from '../../../core/api/models';
import { Bounds } from '../../../core/maps/map-provider';
import { PlatformService } from '../../../core/services/platform.service';
import { StorageService } from '../../../core/services/storage.service';
import {
  countActiveFilters, filtersFromParams, filtersToParams, filtersToQuery, SearchFilters
} from '../../../shared/models/search-filters';

export type ViewMode = 'grid' | 'list' | 'map' | 'split';
type Status = 'idle' | 'loading' | 'loadingMore' | 'success' | 'error';

interface SearchState {
  filters: SearchFilters;
  /** Last page loaded (infinite scroll appends pages). */
  page: number;
  items: ListingCardDto[];
  totalCount: number;
  totalPages: number;
  status: Status;
  view: ViewMode;
  mapPoints: MapPointDto[];
  mapTruncated: boolean;
  mapLoading: boolean;
  hoveredId: string | null;
  selectedId: string | null;
  updateOnMove: boolean;
}

const PAGE_SIZE = 20;
const VIEW_KEY = 'search-view';
/** Whole country, used for the first map request when the URL has no bounding box. */
const SYRIA_BOUNDS: Bounds = { minLat: 32.2, minLng: 35.5, maxLat: 37.5, maxLng: 42.5 };

const initialState: SearchState = {
  filters: {},
  page: 1,
  items: [],
  totalCount: 0,
  totalPages: 0,
  status: 'idle',
  view: 'grid',
  mapPoints: [],
  mapTruncated: false,
  mapLoading: false,
  hoveredId: null,
  selectedId: null,
  updateOnMove: true
};

/**
 * Search page state. The URL query string is the single source of truth for filters:
 * UI changes call applyFilters() → router navigation → syncFromUrl() → requests.
 * That makes results shareable, keeps Back/Forward working, and lets SSR render any search from its URL.
 */
export const SearchStore = signalStore(
  withState(initialState),

  withComputed(store => ({
    activeFilterCount: computed(() => countActiveFilters(store.filters())),
    hasMore: computed(() => store.page() < store.totalPages()),
    isLoading: computed(() => store.status() === 'loading'),
    showsMap: computed(() => store.view() === 'map' || store.view() === 'split'),
    showsList: computed(() => store.view() !== 'map'),
    hasBounds: computed(() => store.filters().minLat != null && store.filters().maxLat != null),
    isEmpty: computed(() => store.status() === 'success' && store.items().length === 0)
  })),

  withMethods(store => {
    const api = inject(ApiService);
    const router = inject(Router);
    const route = inject(ActivatedRoute);
    const platform = inject(PlatformService);
    const storage = inject(StorageService);

    const fetchPage = (filters: SearchFilters, page: number) =>
      api.getPaged<ListingCardDto>('search/listings', filtersToQuery(filters, page, PAGE_SIZE), { skipLoading: page > 1 });

    /** New search: replaces the results (switchMap cancels a previous in-flight search). */
    const loadResults = rxMethod<{ filters: SearchFilters; page: number }>(
      pipe(
        tap(() => patchState(store, { status: 'loading', selectedId: null })),
        switchMap(({ filters, page }) =>
          fetchPage(filters, page).pipe(
            tap((result: PagedResult<ListingCardDto>) => patchState(store, {
              items: result.items, page: result.page, totalCount: result.totalCount, totalPages: result.totalPages, status: 'success'
            })),
            catchError(() => { patchState(store, { status: 'error', items: [] }); return EMPTY; })
          ))
      )
    );

    /** Infinite scroll: appends the next page (exhaustMap ignores triggers while a page is loading). */
    const loadNextPage = rxMethod<void>(
      pipe(
        filter(() => store.status() === 'success' && store.page() < store.totalPages()),
        tap(() => patchState(store, { status: 'loadingMore' })),
        exhaustMap(() =>
          fetchPage(store.filters(), store.page() + 1).pipe(
            tap(result => patchState(store, {
              items: [...store.items(), ...result.items.filter(i => !store.items().some(e => e.id === i.id))],
              page: result.page,
              totalPages: result.totalPages,
              status: 'success'
            })),
            catchError(() => { patchState(store, { status: 'success' }); return EMPTY; })
          ))
      )
    );

    /** Map markers for the current filters (inside the URL bbox, or the whole country). Browser only. */
    const loadMap = rxMethod<SearchFilters>(
      pipe(
        filter(() => platform.isBrowser),
        tap(() => patchState(store, { mapLoading: true })),
        switchMap(filters => {
          const bounds = filters.minLat != null ? {} : SYRIA_BOUNDS;
          return api.get<MapPointsResult>('search/listings/map', filtersToQuery({ ...filters, ...bounds }), { skipLoading: true, silent: true }).pipe(
            tap(result => patchState(store, { mapPoints: result.points, mapTruncated: result.truncated, mapLoading: false })),
            catchError(() => { patchState(store, { mapLoading: false }); return EMPTY; })
          );
        })
      )
    );

    const navigate = (filters: SearchFilters, replaceUrl = false) =>
      void router.navigate([], { relativeTo: route, queryParams: filtersToParams(filters), replaceUrl });

    return {
      /** Called on every query-string change (and once on load, also during SSR). */
      syncFromUrl(params: Params): void {
        const filters = filtersFromParams(params);
        const page = Math.max(1, Number(params['page']) || 1);
        patchState(store, { filters });
        loadResults({ filters, page });
        if (store.showsMap()) loadMap(filters);
      },

      applyFilters(filters: SearchFilters): void {
        navigate(filters);
      },

      loadMore(): void {
        loadNextPage();
      },

      setSort(sort: SearchFilters['sort']): void {
        navigate({ ...store.filters(), sort });
      },

      setView(view: ViewMode): void {
        patchState(store, { view });
        storage.set(VIEW_KEY, view);
        if ((view === 'map' || view === 'split') && store.mapPoints().length === 0) loadMap(store.filters());
      },

      /** Restores the remembered view mode (browser only, after hydration). */
      restoreView(): void {
        const saved = storage.get(VIEW_KEY) as ViewMode | null;
        if (saved && saved !== store.view()) this.setView(saved);
      },

      /** User moved the map: limit results to the visible area (URL replaced, not pushed: no history spam). */
      setBounds(bounds: Bounds): void {
        if (!store.updateOnMove()) return;
        const round = (v: number) => Math.round(v * 1e4) / 1e4;
        navigate({
          ...store.filters(),
          minLat: round(bounds.minLat), minLng: round(bounds.minLng), maxLat: round(bounds.maxLat), maxLng: round(bounds.maxLng)
        }, true);
      },

      clearBounds(): void {
        navigate({ ...store.filters(), minLat: null, minLng: null, maxLat: null, maxLng: null });
      },

      setUpdateOnMove(value: boolean): void {
        patchState(store, { updateOnMove: value });
      },

      hover(id: string | null): void {
        patchState(store, { hoveredId: id });
      },

      select(id: string | null): void {
        patchState(store, { selectedId: id });
      },

      clearFilters(): void {
        const f = store.filters();
        navigate({ offerType: f.offerType, sort: f.sort });
      }
    };
  })
);
