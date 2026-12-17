import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, finalize, switchMap, throwError } from 'rxjs';
import { API_BASE_URL, SILENT_ERROR, SKIP_AUTH_REFRESH, SKIP_LOADING } from '../api/api.service';
import { AuthService } from '../auth/auth.service';
import { LanguageService } from '../i18n/language.service';
import { LoadingService } from '../services/loading.service';
import { NotifyService } from '../services/notify.service';

const isApi = (req: HttpRequest<unknown>, base: string) => req.url.startsWith(base);
const AUTH_ENDPOINTS = /\/auth\/(refresh|login|register|otp\/|password\/(forgot|reset))/;

/** Top loading bar for API calls (background calls opt out with SKIP_LOADING). */
export const loadingInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.context.get(SKIP_LOADING) || !isApi(req, inject(API_BASE_URL))) return next(req);
  const loading = inject(LoadingService);
  loading.start();
  return next(req).pipe(finalize(() => loading.stop()));
};

/** Every API call carries the UI language: the API answers with localized names and messages. */
export const languageInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApi(req, inject(API_BASE_URL))) return next(req);
  return next(req.clone({ setHeaders: { 'Accept-Language': inject(LanguageService).lang() } }));
};

/**
 * Adds the JWT; on 401 refreshes once (shared by all concurrent requests) and retries.
 * If the refresh fails the session is cleared and the user is sent to login.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const base = inject(API_BASE_URL);
  if (!isApi(req, base)) return next(req);

  const auth = inject(AuthService);
  const withToken = (token: string | null) =>
    token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(withToken(auth.accessToken())).pipe(
    catchError((error: unknown) => {
      const canRefresh = error instanceof HttpErrorResponse && error.status === 401 &&
        !req.context.get(SKIP_AUTH_REFRESH) && !AUTH_ENDPOINTS.test(req.url) && auth.hasSession();
      if (!canRefresh) return throwError(() => error);

      const wasSignedIn = auth.isLoggedIn(); // captured before refresh() may clear the user
      return auth.refresh().pipe(
        switchMap(token => {
          if (!token) {
            // Token rejected → signed out (tell the user). A transient failure keeps the session; this request just fails.
            if (!auth.hasSession()) auth.handleSessionExpired(wasSignedIn);
            return throwError(() => error);
          }
          return next(withToken(token));
        })
      );
    })
  );
};

/**
 * Shows the API's translated message as a toast. Not toasted: SILENT_ERROR requests, 401 (handled by auth),
 * and GET 404 (pages render their own "not found" state).
 */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const notify = inject(NotifyService);
  const base = inject(API_BASE_URL);

  return next(req).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || req.context.get(SILENT_ERROR) || !isApi(req, base)) {
        return throwError(() => error);
      }
      if (error.status === 401 || (error.status === 404 && req.method === 'GET')) return throwError(() => error);

      if (error.status === 0) notify.error('errors.network');
      else if (error.status === 429) notify.warn(error.error?.message ?? 'errors.unknown');
      else notify.error(error.error?.message ?? 'errors.unknown');

      return throwError(() => error);
    })
  );
};
