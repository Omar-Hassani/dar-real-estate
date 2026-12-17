import { Params } from '@angular/router';
import { QueryParams } from '../../core/api/api.service';
import {
  DirectionFlag, FinishingType, FurnishingStatus, LISTING_SORTS, ListingSort, OfferType, PowerBackupFlag, RentPeriod,
  SearchListingsQuery, WaterSourceFlag
} from '../../core/api/models';

/**
 * UI-side search filters. Same names as the API's SearchListingsQuery, so the object is sent as-is,
 * serialized to the URL (shareable results) and stored in saved searches.
 */
export interface SearchFilters {
  offerType?: OfferType | null;
  rentPeriod?: RentPeriod | null;
  propertyTypeIds?: number[];
  governorateId?: number | null;
  cityId?: number | null;
  neighborhoodIds?: number[];
  minPrice?: number | null;
  maxPrice?: number | null;
  currency?: 'USD' | 'SYP';
  minArea?: number | null;
  maxArea?: number | null;
  minBedrooms?: number | null;
  minBathrooms?: number | null;
  minFinishing?: FinishingType | null;
  furnishing?: FurnishingStatus | null;
  ownershipTypeIds?: number[];
  minElectricityHours?: number | null;
  powerBackup?: PowerBackupFlag[];
  waterSource?: WaterSourceFlag[];
  amenityIds?: number[];
  isNegotiable?: boolean | null;
  onlyWithPhotos?: boolean;
  onlyVerifiedAdvertisers?: boolean;
  publishedWithinDays?: number | null;
  q?: string | null;
  sort?: ListingSort;
  lat?: number | null;
  lng?: number | null;
  radiusKm?: number | null;
  minLat?: number | null;
  minLng?: number | null;
  maxLat?: number | null;
  maxLng?: number | null;
  direction?: DirectionFlag[];
}

const NUMBER_KEYS = ['governorateId', 'cityId', 'minPrice', 'maxPrice', 'minArea', 'maxArea', 'minBedrooms', 'minBathrooms',
  'minElectricityHours', 'publishedWithinDays', 'lat', 'lng', 'radiusKm', 'minLat', 'minLng', 'maxLat', 'maxLng'] as const;
const NUMBER_ARRAY_KEYS = ['propertyTypeIds', 'neighborhoodIds', 'ownershipTypeIds', 'amenityIds'] as const;
const STRING_ARRAY_KEYS = ['powerBackup', 'waterSource'] as const;
const STRING_KEYS = ['offerType', 'rentPeriod', 'currency', 'minFinishing', 'furnishing', 'q', 'sort'] as const;
const BOOL_KEYS = ['isNegotiable', 'onlyWithPhotos', 'onlyVerifiedAdvertisers'] as const;

/** Keys that define the map viewport, not the user's intent (excluded from "active filters" and saved searches). */
export const GEO_KEYS = ['lat', 'lng', 'radiusKm', 'minLat', 'minLng', 'maxLat', 'maxLng'] as const;

/** URL → filters (tolerant: invalid values are dropped). */
export function filtersFromParams(params: Params): SearchFilters {
  const f: Record<string, unknown> = {};
  for (const key of NUMBER_KEYS) {
    const n = Number(params[key]);
    if (params[key] !== undefined && params[key] !== '' && Number.isFinite(n)) f[key] = n;
  }
  for (const key of NUMBER_ARRAY_KEYS) {
    const values = ([] as string[]).concat(params[key] ?? []).map(Number).filter(Number.isFinite);
    if (values.length) f[key] = values;
  }
  for (const key of STRING_ARRAY_KEYS) {
    const values = ([] as string[]).concat(params[key] ?? []).filter(Boolean);
    if (values.length) f[key] = values;
  }
  for (const key of STRING_KEYS) if (typeof params[key] === 'string' && params[key]) f[key] = params[key];
  for (const key of BOOL_KEYS) if (params[key] === 'true') f[key] = true;
  if (f['sort'] && !LISTING_SORTS.includes(f['sort'] as ListingSort)) delete f['sort'];
  return f as SearchFilters;
}

/** Filters → URL query params (empty values removed → clean, shareable URLs). */
export function filtersToParams(filters: SearchFilters): Params {
  const params: Params = {};
  for (const [key, value] of Object.entries(filters)) {
    if (value === null || value === undefined || value === '' || value === false) continue;
    if (Array.isArray(value) && value.length === 0) continue;
    if (key === 'sort' && value === 'Newest') continue;
    if (key === 'currency' && value === 'USD') continue;
    params[key] = value;
  }
  return params;
}

/** Filters → API query (SearchListingsQuery). */
export function filtersToQuery(filters: SearchFilters, page = 1, pageSize = 20): QueryParams {
  const query: SearchListingsQuery = { ...filtersToParams(filters), page, pageSize };
  return query as QueryParams;
}

/** Number of user-chosen filters (badge on the "Filters" button). */
export function countActiveFilters(filters: SearchFilters): number {
  const ignored = new Set<string>([...GEO_KEYS, 'sort', 'currency', 'offerType']);
  return Object.entries(filtersToParams(filters)).filter(([k]) => !ignored.has(k)).length;
}

export function withoutGeo(filters: SearchFilters): SearchFilters {
  const copy = { ...filters } as Record<string, unknown>;
  for (const key of GEO_KEYS) delete copy[key];
  return copy as SearchFilters;
}
