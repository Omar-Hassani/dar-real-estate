import { afterNextRender, ChangeDetectionStrategy, Component, computed, ElementRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { catchError, filter, finalize, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AdminStatsDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon, IconName } from '../../../../shared/ui/icon/icon';

interface AdminNavItem {
  path: string;
  icon: IconName;
  label: string;
  exact?: boolean;
  badge?: number;
}

/**
 * Admin / moderator area. Moderators see moderation, reports and agencies; admins also see users,
 * exchange rates and the audit log. Badges show the work waiting (refreshed on each navigation).
 */
@Component({
  selector: 're-admin-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './admin-layout.html',
  styleUrl: './admin-layout.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminLayout {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly platform = inject(PlatformService);
  protected readonly auth = inject(AuthService);
  protected readonly openingJobs = signal(false);

  /**
   * Hangfire dashboard (admins): the API sets a 15-minute cookie limited to /hangfire, then the dashboard opens in a
   * new tab (/hangfire is proxied to the API like /api). The tab is opened inside the click so it isn't blocked.
   */
  protected openJobs(): void {
    const win = this.platform.window;
    if (!win || this.openingJobs()) return;
    const tab = win.open('', '_blank');
    this.openingJobs.set(true);
    this.api.post<{ url: string; expiresAt: string }>('admin/jobs/dashboard-session', undefined, { skipLoading: true })
      .pipe(finalize(() => this.openingJobs.set(false)))
      .subscribe({
        next: () => {
          if (tab) { tab.opener = null; tab.location.href = '/hangfire'; }
          else win.location.href = '/hangfire';
        },
        error: () => tab?.close()
      });
  }

  private readonly navigated$ = this.router.events.pipe(filter(e => e instanceof NavigationEnd), startWith(null));

  /** Waiting work, refreshed after each navigation inside the admin area. */
  private readonly counts = toSignal(
    this.navigated$.pipe(switchMap(() =>
      this.api.get<AdminStatsDto>('admin/stats/overview', { days: 1 }, { skipLoading: true, silent: true }).pipe(catchError(() => of(null))))),
    { initialValue: null });

  protected readonly items = computed<AdminNavItem[]>(() => {
    const c = this.counts();
    const items: AdminNavItem[] = [
      { path: 'admin', icon: 'chart', label: 'admin.nav.overview', exact: true },
      { path: 'admin/moderation', icon: 'shield-check', label: 'admin.nav.moderation', badge: c?.pendingReviews || undefined },
      { path: 'admin/reports', icon: 'flag', label: 'admin.nav.reports', badge: c?.openReports || undefined },
      { path: 'admin/agencies', icon: 'building', label: 'admin.nav.agencies', badge: c?.pendingAgencies || undefined }
    ];
    if (this.auth.isAdmin()) {
      items.push(
        { path: 'admin/users', icon: 'users', label: 'admin.nav.users' },
        { path: 'admin/exchange-rates', icon: 'banknote', label: 'admin.nav.rates' },
        { path: 'admin/audit', icon: 'file-check', label: 'admin.nav.audit' }
      );
    }
    return items;
  });

  constructor() {
    // Phones: the menu is a horizontal strip — keep the current section in view.
    afterNextRender(() => this.revealActive());
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => this.revealActive());
  }

  private revealActive(): void {
    this.platform.window?.requestAnimationFrame(() =>
      this.host.nativeElement.querySelector('.nav a.active')?.scrollIntoView({ inline: 'center', block: 'nearest' }));
  }
}
