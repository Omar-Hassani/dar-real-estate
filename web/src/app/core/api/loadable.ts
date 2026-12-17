import { HttpErrorResponse } from '@angular/common/http';
import { catchError, map, Observable, of, startWith } from 'rxjs';

/** A page's main resource with its state, so templates can @switch on loading / found / missing / failed. */
export type Loadable<T> =
  | { status: 'loading'; data: null }
  | { status: 'success'; data: T }
  | { status: 'notFound' | 'error'; data: null };

export const LOADING: Loadable<never> = { status: 'loading', data: null };

/**
 * Wraps a request: emits "loading" first, then the data, or "notFound" (HTTP 404) / "error".
 * Use with silent requests — the page shows its own not-found / retry state instead of a toast.
 */
export function loadable<T>(request: Observable<T>): Observable<Loadable<T>> {
  return request.pipe(
    map(data => ({ status: 'success', data }) as Loadable<T>),
    catchError((error: unknown) =>
      of({ status: error instanceof HttpErrorResponse && error.status === 404 ? 'notFound' : 'error', data: null } as Loadable<T>)),
    startWith(LOADING as Loadable<T>)
  );
}
