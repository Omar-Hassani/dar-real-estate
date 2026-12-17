import { afterNextRender, ChangeDetectionStrategy, Component, computed, ElementRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { PlatformService } from '../../../../core/services/platform.service';
import { SeoService } from '../../../../core/services/seo.service';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { AuthService } from '../../../../core/auth/auth.service';
import { FavoritesService } from '../../../../core/services/favorites.service';
import { ChatService } from '../../../../core/chat/chat.service';
import { NotificationCenter } from '../../../../core/notifications/notification-center.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { Icon, IconName } from '../../../../shared/ui/icon/icon';
import { formatPhone } from '../../../../shared/utils/phone';

interface DashboardNavItem {
  path: string;
  icon: IconName;
  label: string;
  exact?: boolean;
  badge?: number;
}

/** Frame of the signed-in area: side menu on desktop, scrollable tabs on phones. */
@Component({
  selector: 're-dashboard-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslocoPipe, LocalizePipe, Avatar, Icon],
  templateUrl: './dashboard-layout.html',
  styleUrl: './dashboard-layout.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class DashboardLayout {
  protected readonly auth = inject(AuthService);
  private readonly favorites = inject(FavoritesService);
  private readonly chat = inject(ChatService);
  private readonly notifications = inject(NotificationCenter);

  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly platform = inject(PlatformService);

  protected readonly phone = computed(() => formatPhone(this.auth.user()?.phoneNumber));

  constructor() {
    // Private area: never indexed (also disallowed in robots.txt).
    inject(SeoService).set({ title: inject(TranslocoService).translate('dashboard.nav.overview'), noIndex: true });

    // Unread messages badge (kept live by the realtime connection once it is open).
    this.chat.refreshUnread();

    // Phones: the menu is a horizontal strip — keep the current section's pill in view.
    afterNextRender(() => this.revealActive());
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => this.revealActive());
  }

  private revealActive(): void {
    this.platform.window?.requestAnimationFrame(() =>
      this.host.nativeElement.querySelector('.nav a.active')?.scrollIntoView({ inline: 'center', block: 'nearest' }));
  }

  protected readonly items = computed<DashboardNavItem[]>(() => [
    { path: 'dashboard', icon: 'grid', label: 'dashboard.nav.overview', exact: true },
    { path: 'dashboard/listings', icon: 'list', label: 'dashboard.nav.listings' },
    { path: 'dashboard/messages', icon: 'chat', label: 'dashboard.nav.messages', badge: this.chat.unread().totalUnread || undefined },
    { path: 'dashboard/notifications', icon: 'bell', label: 'nav.notifications', badge: this.notifications.unread() || undefined },
    { path: 'dashboard/favorites', icon: 'heart', label: 'dashboard.nav.favorites', badge: this.favorites.count() || undefined },
    { path: 'dashboard/saved-searches', icon: 'bookmark', label: 'dashboard.nav.savedSearches' },
    { path: 'dashboard/profile', icon: 'user', label: 'dashboard.nav.profile' },
    { path: 'dashboard/agency', icon: 'building', label: 'dashboard.nav.agency' }
  ]);
}
