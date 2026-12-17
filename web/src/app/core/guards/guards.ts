import { inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { ActivatedRouteSnapshot, CanActivateFn, CanMatchFn, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { filter, map, Observable, take } from 'rxjs';
import { AuthService, Role } from '../auth/auth.service';
import { isLang, LanguageService } from '../i18n/language.service';

/** Matches only /ar/... and /en/... */
export const langMatchGuard: CanMatchFn = (_route, segments) => isLang(segments[0]?.path);

/** Applies the URL language and waits for its translations (so SSR renders translated HTML). */
export const langActivateGuard: CanActivateFn = route => {
  const lang = route.paramMap.get('lang');
  return isLang(lang) ? inject(LanguageService).use(lang).pipe(map(() => true)) : false;
};

/** Waits for the startup silent refresh before deciding (avoids a false redirect on reload). */
function whenAuthReady<T>(decide: (auth: AuthService) => T): Observable<T> {
  const auth = inject(AuthService);
  return toObservable(auth.initialized).pipe(filter(Boolean), take(1), map(() => decide(auth)));
}

export const authGuard: CanActivateFn = (_route: ActivatedRouteSnapshot, state: RouterStateSnapshot) => {
  const router = inject(Router);
  const language = inject(LanguageService);
  return whenAuthReady<boolean | UrlTree>(auth =>
    auth.isLoggedIn()
      ? true
      : router.createUrlTree(language.link('auth/login'), { queryParams: { returnUrl: state.url } }));
};

/** Signed-in users don't see login/register pages. */
export const guestGuard: CanActivateFn = route => {
  const router = inject(Router);
  const language = inject(LanguageService);
  return whenAuthReady<boolean | UrlTree>(auth => {
    if (!auth.isLoggedIn()) return true;
    const returnUrl = route.queryParamMap.get('returnUrl');
    return returnUrl?.startsWith('/') ? router.parseUrl(returnUrl) : router.createUrlTree(language.link(''));
  });
};

/** roleGuard('Admin'), roleGuard('Admin', 'Moderator'), roleGuard('Agency') */
export function roleGuard(...roles: Role[]): CanActivateFn {
  return (_route, state) => {
    const router = inject(Router);
    const language = inject(LanguageService);
    return whenAuthReady<boolean | UrlTree>(auth => {
      if (!auth.isLoggedIn()) return router.createUrlTree(language.link('auth/login'), { queryParams: { returnUrl: state.url } });
      return auth.hasRole(...roles) ? true : router.createUrlTree(language.link(''));
    });
  };
}
