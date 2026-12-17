import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, map, of } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { ListingStatus, MyListingsSummaryDto, MyProfileDto, SavedSearchDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { FavoritesService } from '../../../../core/services/favorites.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon, IconName } from '../../../../shared/ui/icon/icon';

interface StatCard { status: ListingStatus; icon: IconName; count: number; tone: 'primary' | 'accent' | 'muted' | 'danger' }

/** /dashboard — counts per status, active-listings quota, shortcuts, profile completeness. */
@Component({
  selector: 're-dashboard-overview',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Overview {
  private readonly api = inject(ApiService);
  protected readonly auth = inject(AuthService);
  protected readonly favorites = inject(FavoritesService);
  protected readonly currency = inject(CurrencyService);

  protected readonly summary = toSignal(
    this.api.get<MyListingsSummaryDto>('listings/mine/summary', undefined, { silent: true }).pipe(catchError(() => of(null))),
    { initialValue: undefined });

  protected readonly savedSearches = toSignal(
    this.api.get<SavedSearchDto[]>('saved-searches', undefined, { skipLoading: true, silent: true }).pipe(
      map(list => list.length), catchError(() => of(null))),
    { initialValue: null });

  private readonly profile = toSignal(
    this.api.get<MyProfileDto>('users/me', undefined, { skipLoading: true, silent: true }).pipe(catchError(() => of(null))),
    { initialValue: null });

  protected readonly firstName = computed(() => this.auth.user()?.fullName.split(/\s+/)[0] ?? '');

  protected readonly active = computed(() => {
    const s = this.summary();
    return s ? s.published + s.pendingReview : 0;
  });
  protected readonly quotaPercent = computed(() => {
    const s = this.summary();
    return s ? Math.min(100, Math.round((this.active() / Math.max(1, s.activeLimit)) * 100)) : 0;
  });

  protected readonly cards = computed<StatCard[]>(() => {
    const s = this.summary();
    if (!s) return [];
    return [
      { status: 'Published', icon: 'circle-check', count: s.published, tone: 'primary' },
      { status: 'PendingReview', icon: 'clock', count: s.pendingReview, tone: 'accent' },
      { status: 'Draft', icon: 'pencil', count: s.draft, tone: 'muted' },
      { status: 'Rejected', icon: 'alert', count: s.rejected, tone: 'danger' },
      { status: 'Expired', icon: 'calendar', count: s.expired, tone: 'muted' }
    ];
  });

  /** What is missing to make the profile trustworthy (shown as a checklist). */
  protected readonly missing = computed(() => {
    const p = this.profile();
    if (!p) return [];
    return [
      !p.avatarUrl ? 'avatar' : null,
      !p.whatsAppNumber ? 'whatsApp' : null,
      !p.email ? 'email' : null
    ].filter((x): x is string => x !== null);
  });
}
