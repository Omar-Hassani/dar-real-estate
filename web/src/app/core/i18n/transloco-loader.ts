import { Injectable } from '@angular/core';
import { Translation, TranslocoLoader } from '@jsverse/transloco';
import { from, Observable } from 'rxjs';

/**
 * Translations are bundled as lazy JS chunks (dynamic import of the JSON files):
 * - identical on server and browser (no absolute URL needed during SSR),
 * - each feature scope (search, admin, ...) is downloaded only when its route loads,
 * - cached by the service worker like any other chunk.
 * Paths: "ar" (root) or "auth/ar" (scope).
 */
@Injectable({ providedIn: 'root' })
export class TranslocoBundleLoader implements TranslocoLoader {
  getTranslation(path: string): Observable<Translation> {
    const [first, second] = path.split('/');
    const load = second
      ? import(`../../../i18n/${first}/${second}.json`)
      : import(`../../../i18n/${first}.json`);
    return from(load.then(m => (m.default ?? m) as Translation));
  }
}
