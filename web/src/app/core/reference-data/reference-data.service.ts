import { inject, Injectable } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';
import { computed } from '@angular/core';
import { map, Observable, shareReplay, startWith, switchMap } from 'rxjs';
import { ApiService } from '../api/api.service';
import { CityDto, GovernorateDto, LocationSuggestionDto, LookupsBundleDto, NeighborhoodDto, ResolvedLocationDto } from '../api/models';

/**
 * Lookups and locations, fetched once per language and shared (the API caches them 24h too).
 * Re-fetched automatically when the language changes because names are localized server-side.
 */
@Injectable({ providedIn: 'root' })
export class ReferenceDataService {
  private readonly api = inject(ApiService);
  private readonly transloco = inject(TranslocoService);

  private readonly lang$ = this.transloco.langChanges$;
  private readonly cache = new Map<string, Observable<unknown>>();

  readonly lookups$ = this.lang$.pipe(
    switchMap(lang => this.cached(`lookups:${lang}`, () => this.api.get<LookupsBundleDto>('lookups', undefined, { skipLoading: true }))),
    shareReplay({ bufferSize: 1, refCount: false })
  );
  readonly lookups = toSignal(this.lookups$, { initialValue: null });
  readonly propertyTypes = computed(() => this.lookups()?.propertyTypes ?? []);
  readonly amenityGroups = computed(() => this.lookups()?.amenities ?? []);
  readonly ownershipTypes = computed(() => this.lookups()?.ownershipTypes ?? []);
  readonly reportReasons = computed(() => this.lookups()?.reportReasons ?? []);

  readonly governorates$ = this.lang$.pipe(
    switchMap(lang => this.cached(`gov:${lang}`, () => this.api.get<GovernorateDto[]>('locations/governorates', undefined, { skipLoading: true }))),
    shareReplay({ bufferSize: 1, refCount: false })
  );
  readonly governorates = toSignal(this.governorates$.pipe(startWith([] as GovernorateDto[])), { initialValue: [] });

  cities(governorateId: number): Observable<CityDto[]> {
    return this.lang$.pipe(switchMap(lang => this.cached(`cities:${governorateId}:${lang}`,
      () => this.api.get<CityDto[]>(`locations/governorates/${governorateId}/cities`, undefined, { skipLoading: true }))));
  }

  neighborhoods(cityId: number): Observable<NeighborhoodDto[]> {
    return this.lang$.pipe(switchMap(lang => this.cached(`nb:${cityId}:${lang}`,
      () => this.api.get<NeighborhoodDto[]>(`locations/cities/${cityId}/neighborhoods`, undefined, { skipLoading: true }))));
  }

  searchLocations(q: string): Observable<LocationSuggestionDto[]> {
    return this.api.get<LocationSuggestionDto[]>('locations/search', { q }, { skipLoading: true, silent: true });
  }

  resolve(lat: number, lng: number): Observable<ResolvedLocationDto> {
    return this.api.get<ResolvedLocationDto>('locations/resolve', { lat, lng }, { skipLoading: true, silent: true });
  }

  propertyTypeName(id: number | null | undefined): string | null {
    return this.propertyTypes().find(p => p.id === id)?.name ?? null;
  }

  private cached<T>(key: string, factory: () => Observable<T>): Observable<T> {
    let entry = this.cache.get(key) as Observable<T> | undefined;
    if (!entry) {
      entry = factory().pipe(shareReplay({ bufferSize: 1, refCount: false }));
      this.cache.set(key, entry);
    }
    return entry;
  }

  /** Name of a governorate from the cached list. */
  governorateName(id: number | null | undefined): Observable<string | null> {
    return this.governorates$.pipe(map(list => list.find(g => g.id === id)?.name ?? null));
  }
}
