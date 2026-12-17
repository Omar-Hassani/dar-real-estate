import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';
import { FavoriteDto, PagedResult } from '../../../../core/api/models';
import { CurrencyService } from '../../../../core/services/currency.service';
import { FavoritesService } from '../../../../core/services/favorites.service';
import { NetworkService } from '../../../../core/services/network.service';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { SkeletonCard } from '../../../../shared/ui/skeleton-card/skeleton-card';

const PAGE_SIZE = 20;

/**
 * /dashboard/favorites — saved listings with "price dropped" and "no longer available" marks.
 * The first page is mirrored to IndexedDB, so the list still opens without a connection.
 */
@Component({
  selector: 're-favorites',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, PropertyCard, EmptyState, Icon, SkeletonCard],
  templateUrl: './favorites.html',
  styleUrl: './favorites.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Favorites {
  protected readonly favorites = inject(FavoritesService);
  private readonly network = inject(NetworkService);
  private readonly currency = inject(CurrencyService);

  private readonly loaded = signal<FavoriteDto[] | null>(null);
  protected readonly offline = signal(false);
  protected readonly hasNext = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly total = signal(0);
  private page = 1;

  /** Hearts removed on this page disappear at once (the service updates the ids optimistically). */
  protected readonly items = computed(() => {
    const list = this.loaded();
    if (list === null) return null;
    return this.offline() ? list : list.filter(f => this.favorites.isFavorite(f.listing.id));
  });

  protected readonly placeholders = [1, 2, 3, 4];
  /** First loaded card gets image priority; stable when hearts are removed (priority must never change on a card). */
  protected readonly firstId = computed(() => this.loaded()?.[0]?.listing.id ?? null);

  constructor() {
    this.load();
    // Back online after showing the offline copy → refresh.
    effect(() => {
      if (this.network.online() && untracked(this.offline)) untracked(() => this.load());
    });
  }

  protected loadMore(): void {
    if (this.loadingMore() || !this.hasNext()) return;
    this.loadingMore.set(true);
    this.favorites.load(this.page + 1, PAGE_SIZE)
      .pipe(finalize(() => this.loadingMore.set(false)))
      .subscribe(result => this.apply(result, true));
  }

  protected priceDrop(f: FavoriteDto): string | null {
    if (!f.priceDropped || f.priceAtSave === null) return null;
    const percent = Math.round((1 - f.listing.price.amount / f.priceAtSave) * 100);
    return percent > 0 ? `${this.currency.number(percent)}%` : null;
  }

  private load(): void {
    this.favorites.load(1, PAGE_SIZE).subscribe({
      next: result => {
        this.offline.set(false);
        this.apply(result, false);
        void this.favorites.saveOffline(result);
      },
      error: () => void this.favorites.loadOffline().then(items => {
        this.offline.set(true);
        this.hasNext.set(false);
        this.total.set(items.length);
        this.loaded.set(items);
      })
    });
  }

  private apply(result: PagedResult<FavoriteDto>, append: boolean): void {
    this.page = result.page;
    this.hasNext.set(result.hasNext);
    this.total.set(result.totalCount);
    this.loaded.update(current => (append && current ? [...current, ...result.items] : result.items));
  }
}
