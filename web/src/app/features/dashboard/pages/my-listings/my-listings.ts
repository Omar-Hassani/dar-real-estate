import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { BehaviorSubject, catchError, combineLatest, distinctUntilChanged, filter, finalize, map, of, switchMap, tap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { ListingStatus, ListingStatusDto, MyListingDto, MyListingsSummaryDto, PagedResult } from '../../../../core/api/models';
import { NotifyService } from '../../../../core/services/notify.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { MyListingAction, MyListingRow } from '../../components/my-listing-row/my-listing-row';

const TAB_ORDER: ListingStatus[] = ['Published', 'PendingReview', 'Draft', 'Rejected', 'Expired', 'Sold', 'Rented'];
const SUMMARY_KEY: Record<ListingStatus, keyof MyListingsSummaryDto> = {
  Published: 'published', PendingReview: 'pendingReview', Draft: 'draft', Rejected: 'rejected',
  Expired: 'expired', Sold: 'sold', Rented: 'rented'
};
const PAGE_SIZE = 10;

/** /dashboard/listings?status= — my listings by status, with renew / sold-rented / delete. */
@Component({
  selector: 're-my-listings',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, EmptyState, Icon, MyListingRow],
  templateUrl: './my-listings.html',
  styleUrl: './my-listings.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MyListings {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);

  private readonly refreshSummary$ = new BehaviorSubject<void>(undefined);
  protected readonly summary = toSignal(
    this.refreshSummary$.pipe(switchMap(() => this.api.get<MyListingsSummaryDto>('listings/mine/summary', undefined, { skipLoading: true, silent: true }).pipe(
      catchError(() => of(null))))),
    { initialValue: undefined });

  private readonly requested = toSignal(this.route.queryParamMap.pipe(map(p => p.get('status') as ListingStatus | null)), { initialValue: null });

  /** Tabs with listings (Published always shown). */
  protected readonly tabs = computed(() => {
    const s = this.summary();
    return TAB_ORDER
      .map(status => ({ status, count: s ? (s[SUMMARY_KEY[status]] as number) : 0 }))
      .filter(t => t.status === 'Published' || t.count > 0 || t.status === this.requested());
  });

  protected readonly status = computed<ListingStatus>(() => {
    const requested = this.requested();
    if (requested && TAB_ORDER.includes(requested)) return requested;
    return this.tabs().find(t => t.count > 0)?.status ?? 'Published';
  });

  protected readonly items = signal<MyListingDto[] | null>(null);
  protected readonly hasNext = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly busyId = signal<string | null>(null);
  private page = 1;
  private readonly reload$ = new BehaviorSubject<void>(undefined);

  protected readonly quota = computed(() => {
    const s = this.summary();
    return s ? { active: s.published + s.pendingReview, limit: s.activeLimit } : null;
  });

  constructor() {
    // First page whenever the tab changes or after an action. The default tab needs the summary, so wait for it.
    const status$ = toObservable(computed(() => (this.summary() === undefined ? null : this.status()))).pipe(
      filter((s): s is ListingStatus => s !== null),
      distinctUntilChanged());

    combineLatest([status$, this.reload$]).pipe(
      tap(() => { this.items.set(null); this.page = 1; }),
      switchMap(([status]) => this.fetch(status, 1)),
      takeUntilDestroyed()
    ).subscribe(result => this.apply(result, false));
  }

  protected selectTab(status: ListingStatus): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { status }, replaceUrl: true });
  }

  protected loadMore(): void {
    if (this.loadingMore() || !this.hasNext()) return;
    this.loadingMore.set(true);
    this.fetch(this.status(), this.page + 1)
      .pipe(finalize(() => this.loadingMore.set(false)))
      .subscribe(result => this.apply(result, true));
  }

  protected async onAction(listing: MyListingDto, action: MyListingAction): Promise<void> {
    if (this.busyId()) return;
    const title = listing.title ?? `#${listing.referenceNumber}`;

    if (action === 'delete') {
      const ok = await this.confirm.ask({ danger: true, title: 'dashboard.listings.deleteTitle', message: 'dashboard.listings.deleteText', params: { title } });
      if (!ok) return;
      this.run(listing.id, this.api.delete(`listings/${listing.id}`), 'dashboard.listings.deleted');
      return;
    }

    if (action === 'close') {
      const status: ListingStatus = listing.offerType === 'Rent' ? 'Rented' : 'Sold';
      const ok = await this.confirm.ask({
        title: status === 'Sold' ? 'dashboard.listings.markSoldTitle' : 'dashboard.listings.markRentedTitle',
        message: 'dashboard.listings.closeText', params: { title }
      });
      if (!ok) return;
      this.run(listing.id, this.api.patch<ListingStatusDto>(`listings/${listing.id}/status`, { status }),
        status === 'Sold' ? 'dashboard.listings.markedSold' : 'dashboard.listings.markedRented');
      return;
    }

    this.run(listing.id, this.api.post<ListingStatusDto>(`listings/${listing.id}/renew`), 'dashboard.listings.renewed');
  }

  private run(id: string, request: ReturnType<ApiService['post']>, message: string): void {
    this.busyId.set(id);
    request.pipe(finalize(() => this.busyId.set(null))).subscribe(() => {
      this.notify.success(message);
      this.refreshSummary$.next();
      this.reload$.next();
    });
  }

  private fetch(status: ListingStatus, page: number) {
    return this.api.getPaged<MyListingDto>('listings/mine', { status, page, pageSize: PAGE_SIZE }, { skipLoading: page > 1, silent: true }).pipe(
      catchError(() => of(null as PagedResult<MyListingDto> | null)));
  }

  private apply(result: PagedResult<MyListingDto> | null, append: boolean): void {
    if (!result) { if (!append) this.items.set([]); return; }
    this.page = result.page;
    this.hasNext.set(result.hasNext);
    this.items.update(current => (append && current ? [...current, ...result.items] : result.items));
  }
}
