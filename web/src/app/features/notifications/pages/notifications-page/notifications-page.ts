import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { finalize } from 'rxjs';
import { NotificationDto, NotificationType } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NOTIFICATION_ICONS, NotificationCenter } from '../../../../core/notifications/notification-center.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';

const PAGE_SIZE = 20;

/** Types offered in the filter (the ones the platform sends today). */
const FILTER_TYPES: NotificationType[] = [
  'NewMessage', 'ListingApproved', 'ListingRejected', 'ListingExpiringSoon', 'ListingExpired', 'SavedSearchMatch',
  'PriceDrop', 'VerificationUpdate', 'NewReview', 'ReportUpdate'
];

/** /dashboard/notifications — every notification, newest first, with "unread" and type filters. */
@Component({
  selector: 're-notifications-page',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, EmptyState, Icon],
  templateUrl: './notifications-page.html',
  styleUrl: './notifications-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class NotificationsPage {
  protected readonly center = inject(NotificationCenter);
  protected readonly language = inject(LanguageService);
  private readonly notify = inject(NotifyService);

  protected readonly icons = NOTIFICATION_ICONS;
  protected readonly types = FILTER_TYPES;
  protected readonly placeholders = [1, 2, 3, 4];

  protected readonly unreadOnly = signal(false);
  protected readonly type = signal<NotificationType | null>(null);
  protected readonly items = signal<NotificationDto[] | null>(null);
  protected readonly hasNext = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly busy = signal(false);
  private page = 1;

  constructor() {
    inject(SeoService).set({ title: inject(TranslocoService).translate('notifications.title'), noIndex: true });

    effect(() => {
      this.unreadOnly();
      this.type();
      untracked(() => this.load());
    });

    // Live: a notification that arrives (or is merged) while the page is open shows up on top.
    effect(() => {
      const newest = this.center.lastReceived();
      if (!newest) return;
      untracked(() => {
        const list = this.items();
        if (list === null || !this.matches(newest)) return;
        const existing = list.find(n => n.id === newest.id);
        if (existing && existing.count === newest.count && existing.isRead === newest.isRead) return;
        if (existing && existing.count === newest.count) {
          this.items.set(list.map(n => (n.id === newest.id ? { ...n, isRead: newest.isRead } : n)));
          return;
        }
        this.items.set([newest, ...list.filter(n => n.id !== newest.id)]);
      });
    });
  }

  protected setType(value: string): void {
    this.type.set((value || null) as NotificationType | null);
  }

  protected open(n: NotificationDto): void {
    this.items.update(list => list?.map(x => (x.id === n.id ? { ...x, isRead: true } : x)) ?? null);
    this.center.open(n);
  }

  protected remove(n: NotificationDto, event: Event): void {
    event.stopPropagation();
    this.center.remove(n).subscribe(() => {
      this.items.update(list => list?.filter(x => x.id !== n.id) ?? null);
      this.notify.success('notifications.page.deleted');
    });
  }

  protected markAll(): void {
    this.busy.set(true);
    this.center.markAllRead().pipe(finalize(() => this.busy.set(false))).subscribe(() => {
      this.items.update(list => (this.unreadOnly() ? [] : list?.map(n => ({ ...n, isRead: true })) ?? null));
      this.notify.success('notifications.page.allRead');
    });
  }

  protected loadMore(): void {
    if (this.loadingMore() || !this.hasNext()) return;
    this.loadingMore.set(true);
    this.center.page(this.page + 1, PAGE_SIZE, this.unreadOnly(), this.type())
      .pipe(finalize(() => this.loadingMore.set(false)))
      .subscribe(result => {
        this.page = result.page;
        this.hasNext.set(result.hasNext);
        this.items.update(list => [...(list ?? []), ...result.items.map(fill).filter(n => !list?.some(x => x.id === n.id))]);
      });
  }

  private load(): void {
    this.items.set(null);
    this.center.page(1, PAGE_SIZE, this.unreadOnly(), this.type()).subscribe({
      next: result => {
        this.page = 1;
        this.hasNext.set(result.hasNext);
        this.items.set(result.items.map(fill));
      },
      error: () => this.items.set([])
    });
  }

  private matches(n: NotificationDto): boolean {
    return (!this.unreadOnly() || !n.isRead) && (!this.type() || this.type() === n.type);
  }
}

function fill(n: NotificationDto): NotificationDto {
  return { ...n, body: n.body ?? null, linkPath: n.linkPath ?? null, data: n.data ?? null };
}
