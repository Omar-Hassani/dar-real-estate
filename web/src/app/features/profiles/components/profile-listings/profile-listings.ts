import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, finalize, map, of, switchMap, tap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { ListingCardDto, PagedResult } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { SkeletonCard } from '../../../../shared/ui/skeleton-card/skeleton-card';

const PAGE_SIZE = 12;

/** Published listings of an advertiser or an agency, with "show more" (first page server-rendered). */
@Component({
  selector: 're-profile-listings',
  imports: [TranslocoPipe, PropertyCard, EmptyState, SkeletonCard],
  templateUrl: './profile-listings.html',
  styleUrl: './profile-listings.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ProfileListings {
  private readonly api = inject(ApiService);
  private readonly language = inject(LanguageService);
  protected readonly currency = inject(CurrencyService);

  /** e.g. "users/{id}/listings" or "agencies/{slug}/listings" */
  readonly endpoint = input.required<string>();

  protected readonly items = signal<ListingCardDto[] | null>(null);
  protected readonly total = signal(0);
  protected readonly page = signal(1);
  protected readonly hasNext = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly failed = signal(false);
  protected readonly placeholders = [1, 2, 3, 4];

  protected readonly remaining = computed(() => Math.max(0, this.total() - (this.items()?.length ?? 0)));

  constructor() {
    // First page again when the profile or the language changes.
    toObservable(computed(() => ({ endpoint: this.endpoint(), lang: this.language.lang() }))).pipe(
      tap(() => { this.items.set(null); this.failed.set(false); }),
      switchMap(({ endpoint }) => this.fetch(endpoint, 1)),
      takeUntilDestroyed()
    ).subscribe(result => {
      if (!result) { this.items.set([]); this.failed.set(true); return; }
      this.apply(result, false);
    });
  }

  protected loadMore(): void {
    if (this.loadingMore() || !this.hasNext()) return;
    this.loadingMore.set(true);
    this.fetch(this.endpoint(), this.page() + 1)
      .pipe(finalize(() => this.loadingMore.set(false)))
      .subscribe(result => result && this.apply(result, true));
  }

  private fetch(endpoint: string, page: number) {
    return this.api.getPaged<ListingCardDto>(endpoint, { page, pageSize: PAGE_SIZE }, { skipLoading: page > 1, silent: true }).pipe(
      map(r => r as PagedResult<ListingCardDto> | null),
      catchError(() => of(null)));
  }

  private apply(result: PagedResult<ListingCardDto>, append: boolean): void {
    this.items.update(current => (append && current ? [...current, ...result.items] : result.items));
    this.total.set(result.totalCount);
    this.page.set(result.page);
    this.hasNext.set(result.hasNext);
  }
}
