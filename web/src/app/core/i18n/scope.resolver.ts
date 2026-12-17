import { inject } from '@angular/core';
import { ResolveFn } from '@angular/router';
import { provideTranslocoScope, TranslocoService } from '@jsverse/transloco';
import { forkJoin, map, take } from 'rxjs';
import { LanguageService } from './language.service';

/**
 * Loads feature translation scopes BEFORE the route renders, so the server-rendered HTML
 * contains real text (never raw keys) and there is no flash of keys in the browser.
 */
export function scopeResolver(...scopes: string[]): ResolveFn<boolean> {
  return () => {
    const transloco = inject(TranslocoService);
    const lang = inject(LanguageService).lang();
    return forkJoin(scopes.map(scope => transloco.load(`${scope}/${lang}`).pipe(take(1)))).pipe(map(() => true));
  };
}

/**
 * Route-level helper: providers + resolver for one or more translation scopes.
 * withScope('search') — or withScope('editor', 'listing') when a page reuses another feature's labels.
 */
export function withScope(...scopes: string[]) {
  return {
    providers: [provideTranslocoScope(...scopes)],
    resolve: { i18n: scopeResolver(...scopes) },
    runGuardsAndResolvers: 'paramsChange' as const
  };
}
