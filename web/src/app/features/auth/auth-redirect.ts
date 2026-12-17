import { inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { LanguageService } from '../../core/i18n/language.service';

/** After sign-in: back to ?returnUrl (same-site paths only, prevents open redirects) or home. */
export function injectAuthRedirect(): () => void {
  const router = inject(Router);
  const route = inject(ActivatedRoute);
  const language = inject(LanguageService);
  return () => {
    const returnUrl = route.snapshot.queryParamMap.get('returnUrl');
    if (returnUrl && returnUrl.startsWith('/') && !returnUrl.startsWith('//')) void router.navigateByUrl(returnUrl);
    else void router.navigate(language.link(''));
  };
}
