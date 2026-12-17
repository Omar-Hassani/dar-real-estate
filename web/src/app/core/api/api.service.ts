import { HttpClient, HttpContext, HttpContextToken, HttpErrorResponse, HttpEventType, HttpParams } from '@angular/common/http';
import { inject, Injectable, InjectionToken } from '@angular/core';
import { filter, map, Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ApiError, ApiResponse, PagedResult } from './models';

/** Base URL of the API. Browser: same-origin "/api/v1". Server (SSR): overridden with an absolute URL. */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => environment.apiBaseUrl
});

/** Per-request switches read by the interceptors. */
export const SKIP_LOADING = new HttpContextToken<boolean>(() => false);
export const SILENT_ERROR = new HttpContextToken<boolean>(() => false);
export const SKIP_AUTH_REFRESH = new HttpContextToken<boolean>(() => false);

export interface RequestOptions {
  /** No top loading bar (background calls: counts, autosave). */
  skipLoading?: boolean;
  /** No error toast (the caller shows the error itself). */
  silent?: boolean;
}

export type QueryParams = Record<string, string | number | boolean | readonly (string | number)[] | null | undefined>;

export interface UploadProgress<T> { progress: number; result?: T }

/**
 * Generic client for the .NET API: unwraps ApiResponse<T>.data, builds query strings
 * (arrays repeat the key: ?ids=1&ids=2), and maps options to HttpContext flags.
 */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);

  get<T>(path: string, params?: QueryParams, options?: RequestOptions): Observable<T> {
    return this.http
      .get<ApiResponse<T>>(this.url(path), { params: toHttpParams(params), context: toContext(options) })
      .pipe(map(unwrap));
  }

  getPaged<T>(path: string, params?: QueryParams, options?: RequestOptions): Observable<PagedResult<T>> {
    return this.get<PagedResult<T>>(path, params, options);
  }

  post<T>(path: string, body?: unknown, options?: RequestOptions): Observable<T> {
    return this.http.post<ApiResponse<T>>(this.url(path), body ?? {}, { context: toContext(options) }).pipe(map(unwrap));
  }

  put<T>(path: string, body?: unknown, options?: RequestOptions): Observable<T> {
    return this.http.put<ApiResponse<T>>(this.url(path), body ?? {}, { context: toContext(options) }).pipe(map(unwrap));
  }

  patch<T>(path: string, body?: unknown, options?: RequestOptions): Observable<T> {
    return this.http.patch<ApiResponse<T>>(this.url(path), body ?? {}, { context: toContext(options) }).pipe(map(unwrap));
  }

  /** body: for the few DELETE endpoints that identify the resource in the body (e.g. a push endpoint URL). */
  delete<T = void>(path: string, options?: RequestOptions, body?: unknown): Observable<T> {
    return this.http.delete<ApiResponse<T>>(this.url(path), { context: toContext(options), body }).pipe(map(unwrap));
  }

  /** Multipart upload with progress events (0-100) and the unwrapped result at the end. */
  upload<T>(path: string, form: FormData, method: 'POST' | 'PUT' = 'POST', options?: RequestOptions): Observable<UploadProgress<T>> {
    return this.http
      .request<ApiResponse<T>>(method, this.url(path), {
        body: form,
        reportProgress: true,
        observe: 'events',
        context: toContext({ skipLoading: true, ...options })
      })
      .pipe(
        filter(e => e.type === HttpEventType.UploadProgress || e.type === HttpEventType.Response),
        map(e => {
          if (e.type === HttpEventType.UploadProgress) {
            return { progress: e.total ? Math.round((100 * e.loaded) / e.total) : 0 };
          }
          return { progress: 100, result: unwrap((e as { body: ApiResponse<T> }).body) };
        })
      );
  }

  /**
   * Binary file through the API pipeline (bearer token, refresh). Accepts a relative path or a full
   * API path returned by a DTO (e.g. "/api/v1/admin/agencies/{id}/documents/{docId}").
   */
  download(path: string, options?: RequestOptions): Observable<Blob> {
    const url = path.startsWith(this.base) ? path : this.url(path);
    return this.http.get(url, { responseType: 'blob', context: toContext(options) });
  }

  private url(path: string): string {
    return `${this.base}/${path.replace(/^\//, '')}`;
  }
}

function unwrap<T>(response: ApiResponse<T>): T {
  return response.data as T;
}

function toContext(options?: RequestOptions): HttpContext {
  const context = new HttpContext();
  if (options?.skipLoading) context.set(SKIP_LOADING, true);
  if (options?.silent) context.set(SILENT_ERROR, true);
  return context;
}

export function toHttpParams(params?: QueryParams): HttpParams {
  let result = new HttpParams();
  if (!params) return result;
  for (const [key, value] of Object.entries(params)) {
    if (value === null || value === undefined || value === '') continue;
    if (Array.isArray(value)) {
      for (const item of value) result = result.append(key, String(item));
    } else {
      result = result.set(key, String(value));
    }
  }
  return result;
}

/** Field errors of a failed request (validation 400), keyed by camelCase field name. */
export function apiFieldErrors(error: unknown): Record<string, string> {
  const errors = (error as HttpErrorResponse)?.error?.errors as ApiError[] | undefined;
  return Object.fromEntries((errors ?? []).filter(e => e.field).map(e => [e.field, e.message]));
}

/** Localized message of a failed request (already translated by the API). */
export function apiErrorMessage(error: unknown): string | null {
  return ((error as HttpErrorResponse)?.error?.message as string | undefined) ?? null;
}

/** Stable business error code (e.g. "Listing.NoPhotos") to branch on in the UI. */
export function apiErrorCode(error: unknown): string | null {
  const errors = (error as HttpErrorResponse)?.error?.errors as ApiError[] | undefined;
  return errors?.find(e => e.code)?.code ?? null;
}
