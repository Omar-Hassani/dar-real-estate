import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { get, set } from 'idb-keyval';
import { ApiService } from '../api/api.service';
import { FavoriteDto, PagedResult } from '../api/models';
import { AuthService } from '../auth/auth.service';
import { NotifyService } from './notify.service';
import { PlatformService } from './platform.service';

const OFFLINE_KEY = 'offline-favorites';

/**
 * Favorite ids (hearts everywhere) + the full favorites list mirrored to IndexedDB for offline browsing.
 * Optimistic toggle: the heart changes instantly and rolls back if the API call fails.
 */
@Injectable({ providedIn: 'root' })
export class FavoritesService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly notify = inject(NotifyService);
  private readonly platform = inject(PlatformService);

  private readonly ids = signal<ReadonlySet<string>>(new Set());
  readonly count = computed(() => this.ids().size);

  constructor() {
    // Load ids after sign-in, clear after sign-out.
    effect(() => {
      const loggedIn = this.auth.isLoggedIn();
      untracked(() => {
        if (!loggedIn) { this.ids.set(new Set()); return; }
        this.api.get<string[]>('favorites/ids', undefined, { skipLoading: true, silent: true })
          .subscribe({ next: ids => this.ids.set(new Set(ids)), error: () => undefined });
      });
    });
  }

  isFavorite(listingId: string): boolean {
    return this.ids().has(listingId);
  }

  toggle(listingId: string): void {
    if (!this.auth.requireLogin()) return;

    const adding = !this.isFavorite(listingId);
    this.apply(listingId, adding);
    const request = adding ? this.api.post(`favorites/${listingId}`, undefined, { skipLoading: true }) : this.api.delete(`favorites/${listingId}`, { skipLoading: true });
    request.subscribe({
      next: () => this.notify.success(adding ? 'components.propertyCard.addFavorite' : 'components.propertyCard.removeFavorite'),
      error: () => this.apply(listingId, !adding)
    });
  }

  /** Page of favorites from the API; the first page is mirrored for offline use. */
  load(page = 1, pageSize = 20) {
    return this.api.getPaged<FavoriteDto>('favorites', { page, pageSize });
  }

  async saveOffline(result: PagedResult<FavoriteDto>): Promise<void> {
    if (!this.platform.isBrowser) return;
    try { await set(OFFLINE_KEY, result.items); } catch { /* storage unavailable */ }
  }

  async loadOffline(): Promise<FavoriteDto[]> {
    if (!this.platform.isBrowser) return [];
    try { return (await get<FavoriteDto[]>(OFFLINE_KEY)) ?? []; } catch { return []; }
  }

  private apply(id: string, add: boolean): void {
    this.ids.update(current => {
      const next = new Set(current);
      if (add) next.add(id); else next.delete(id);
      return next;
    });
  }
}
