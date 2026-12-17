import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { MenuItem } from 'primeng/api';
import { DrawerModule } from 'primeng/drawer';
import { MenuModule } from 'primeng/menu';
import { AuthService } from '../../core/auth/auth.service';
import { LanguageService } from '../../core/i18n/language.service';
import { FavoritesService } from '../../core/services/favorites.service';
import { ChatService } from '../../core/chat/chat.service';
import { NotificationBell } from '../notification-bell/notification-bell';
import { LocalizePipe } from '../../shared/pipes/localize.pipe';
import { CurrencySwitcher } from '../../shared/ui/currency-switcher/currency-switcher';
import { Icon } from '../../shared/ui/icon/icon';
import { LanguageSwitcher } from '../../shared/ui/language-switcher/language-switcher';
import { Logo } from '../../shared/ui/logo/logo';
import { ThemeToggle } from '../../shared/ui/theme-toggle/theme-toggle';

@Component({
  selector: 're-header',
  imports: [RouterLink, RouterLinkActive, TranslocoPipe, LocalizePipe, MenuModule, DrawerModule, Icon, Logo,
    LanguageSwitcher, CurrencySwitcher, ThemeToggle, NotificationBell],
  templateUrl: './header.html',
  styleUrl: './header.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Header {
  protected readonly auth = inject(AuthService);
  protected readonly language = inject(LanguageService);
  protected readonly favorites = inject(FavoritesService);
  protected readonly chat = inject(ChatService);
  private readonly transloco = inject(TranslocoService);

  protected readonly drawerOpen = signal(false);

  /** User menu (desktop popup + mobile drawer). Rebuilt when the language or roles change. */
  protected readonly userMenu = computed<MenuItem[]>(() => {
    this.language.lang();
    const t = (k: string) => this.transloco.translate(k);
    const link = (path: string) => this.language.link(path);
    const items: MenuItem[] = [
      { label: t('nav.dashboard'), icon: 'grid', routerLink: link('dashboard'), routerLinkActiveOptions: { exact: true } },
      { label: t('nav.myListings'), icon: 'list', routerLink: link('dashboard/listings') },
      { label: t('nav.messages'), icon: 'chat', routerLink: link('dashboard/messages') },
      { label: t('nav.notifications'), icon: 'bell', routerLink: link('dashboard/notifications') },
      { label: t('nav.favorites'), icon: 'heart', routerLink: link('dashboard/favorites') },
      { label: t('nav.savedSearches'), icon: 'bookmark', routerLink: link('dashboard/saved-searches') },
      { label: t('nav.profile'), icon: 'user', routerLink: link('dashboard/profile') },
      { label: t('nav.myAgency'), icon: 'building', routerLink: link('dashboard/agency') }
    ];
    if (this.auth.isStaff()) items.push({ separator: true }, { label: t('nav.admin'), icon: 'shield', routerLink: link('admin') });
    items.push({ separator: true }, { label: t('nav.logout'), icon: 'logout', command: () => this.auth.logout() });
    return items;
  });

  protected readonly drawerPosition = computed(() => (this.language.isRtl() ? 'right' : 'left'));
}
