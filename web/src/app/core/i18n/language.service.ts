import { computed, inject, Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { PrimeNG } from 'primeng/config';
import { map, Observable, take } from 'rxjs';
import { PlatformService } from '../services/platform.service';
import { StorageService } from '../services/storage.service';
import { PRIMENG_AR, PRIMENG_EN } from './primeng-locale';

export type Lang = 'ar' | 'en';
export const LANGS: readonly Lang[] = ['ar', 'en'];
export const isLang = (value: unknown): value is Lang => value === 'ar' || value === 'en';

const COOKIE = 'lang';

/**
 * The language is part of the URL (/ar/..., /en/...) for SEO (hreflang) and SSR.
 * Switching keeps the same page: only the prefix changes, translations swap in place (no reload).
 */
@Injectable({ providedIn: 'root' })
export class LanguageService {
  private readonly transloco = inject(TranslocoService);
  private readonly primeng = inject(PrimeNG);
  private readonly router = inject(Router);
  private readonly platform = inject(PlatformService);
  private readonly storage = inject(StorageService);

  readonly lang = signal<Lang>('ar');
  readonly dir = computed<'rtl' | 'ltr'>(() => (this.lang() === 'ar' ? 'rtl' : 'ltr'));
  readonly isRtl = computed(() => this.dir() === 'rtl');
  readonly other = computed<Lang>(() => (this.lang() === 'ar' ? 'en' : 'ar'));
  /** Locale for Intl formatting: Arabic text with LATIN digits (clearer for prices and phones). */
  readonly locale = computed(() => (this.lang() === 'ar' ? 'ar-SY-u-nu-latn' : 'en-US'));

  /** Applies a language: <html lang/dir>, Transloco, PrimeNG strings, cookie. Completes when translations are loaded. */
  use(lang: Lang): Observable<void> {
    this.lang.set(lang);
    const html = this.platform.document.documentElement;
    html.setAttribute('lang', lang);
    html.setAttribute('dir', lang === 'ar' ? 'rtl' : 'ltr');
    this.primeng.setTranslation(lang === 'ar' ? PRIMENG_AR : PRIMENG_EN);
    this.storage.setCookie(COOKIE, lang);
    this.transloco.setActiveLang(lang);
    return this.transloco.load(lang).pipe(take(1), map(() => undefined));
  }

  /** Same page in the other language. */
  switchTo(lang: Lang = this.other()): void {
    const url = this.router.url;
    const next = url.replace(/^\/(ar|en)(?=\/|\?|#|$)/, `/${lang}`);
    void this.router.navigateByUrl(next === url ? `/${lang}${url === '/' ? '' : url}` : next);
  }

  /** Preferred language for "/" (cookie → Accept-Language / navigator → Arabic). */
  preferred(): Lang {
    const cookie = this.storage.getCookie(COOKIE);
    if (isLang(cookie)) return cookie;
    const header = this.platform.isBrowser
      ? navigator.language
      : this.platform.requestHeader('accept-language') ?? '';
    return header.toLowerCase().startsWith('en') ? 'en' : 'ar';
  }

  /** "/search" → "/ar/search" */
  link(path: string | readonly unknown[]): unknown[] {
    const parts = typeof path === 'string' ? path.split('/').filter(Boolean) : [...path];
    return ['/', this.lang(), ...parts];
  }
}
