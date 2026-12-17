import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { AuthService } from '../../core/auth/auth.service';
import { FavoritesService } from '../../core/services/favorites.service';
import { LocalizePipe } from '../../shared/pipes/localize.pipe';
import { Icon, IconName } from '../../shared/ui/icon/icon';

interface NavItem { path: string; icon: IconName; label: string; exact?: boolean }

/** Phone-only bottom navigation: 5 items, "Post a listing" in the middle where the thumb rests. */
@Component({
  selector: 're-mobile-bottom-nav',
  imports: [RouterLink, RouterLinkActive, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './mobile-bottom-nav.html',
  styleUrl: './mobile-bottom-nav.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MobileBottomNav {
  private readonly auth = inject(AuthService);
  protected readonly favorites = inject(FavoritesService);

  protected readonly start: NavItem[] = [
    { path: '', icon: 'home', label: 'nav.home', exact: true },
    { path: 'search', icon: 'search', label: 'nav.search' }
  ];

  protected readonly end = computed<NavItem[]>(() => [
    { path: 'dashboard/favorites', icon: 'heart', label: 'nav.favorites' },
    this.auth.isLoggedIn()
      ? { path: 'dashboard', icon: 'user', label: 'nav.account' }
      : { path: 'auth/login', icon: 'user', label: 'nav.login' }
  ]);
}
