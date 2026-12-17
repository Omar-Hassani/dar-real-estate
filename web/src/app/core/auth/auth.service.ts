import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, finalize, map, Observable, of, shareReplay, tap } from 'rxjs';
import { API_BASE_URL, ApiService, SILENT_ERROR, SKIP_AUTH_REFRESH, SKIP_LOADING } from '../api/api.service';
import {
  ApiResponse, AuthResponse, CurrentUserDto, ForgotPasswordRequest, OtpSentResponse, OtpVerifiedResponse,
  PasswordLoginRequest, RegisterRequest, ResetPasswordRequest, SendOtpRequest, VerifyOtpRequest
} from '../api/models';
import { LanguageService } from '../i18n/language.service';
import { NotifyService } from '../services/notify.service';
import { PlatformService } from '../services/platform.service';
import { StorageService } from '../services/storage.service';

export type Role = 'User' | 'Agency' | 'Moderator' | 'Admin';
const SESSION_FLAG = 'has_session';

/**
 * Session state as Signals.
 * - Access token: in memory only (never in localStorage → not stealable by XSS).
 * - Refresh token: HttpOnly cookie set by the API (path /api). On startup the browser silently refreshes.
 * - Concurrent 401s share ONE refresh request (see refresh()).
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ApiService);
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);
  private readonly router = inject(Router);
  private readonly storage = inject(StorageService);
  private readonly platform = inject(PlatformService);
  private readonly notify = inject(NotifyService);
  private readonly language = inject(LanguageService);

  private readonly token = signal<string | null>(null);
  readonly user = signal<CurrentUserDto | null>(null);
  /** True once the startup silent refresh finished (guards wait for it). */
  readonly initialized = signal(false);

  readonly isLoggedIn = computed(() => this.user() !== null);
  readonly roles = computed(() => (this.user()?.roles ?? []) as Role[]);
  readonly isAdmin = computed(() => this.roles().includes('Admin'));
  readonly isStaff = computed(() => this.isAdmin() || this.roles().includes('Moderator'));
  readonly isAgency = computed(() => this.roles().includes('Agency'));

  private refreshInFlight$: Observable<string | null> | null = null;
  private expiredHandledAt = 0;

  accessToken(): string | null {
    return this.token();
  }

  hasRole(...roles: Role[]): boolean {
    return roles.some(r => this.roles().includes(r));
  }

  /** Called once at startup (APP_INITIALIZER). Never blocks rendering on the server. */
  init(): Observable<unknown> {
    if (this.platform.isServer || !this.storage.get(SESSION_FLAG)) {
      this.initialized.set(true);
      return of(null);
    }
    return this.refresh().pipe(finalize(() => this.initialized.set(true)));
  }

  // ---------------- OTP / registration / login ----------------

  sendOtp(request: SendOtpRequest): Observable<OtpSentResponse> {
    return this.api.post<OtpSentResponse>('auth/otp/send', request);
  }

  /** Login purpose returns a session; Registration / PasswordReset return a verification token. */
  verifyOtp(request: VerifyOtpRequest): Observable<OtpVerifiedResponse> {
    return this.api.post<OtpVerifiedResponse>('auth/otp/verify', request).pipe(
      tap(result => { if (result.auth) this.setSession(result.auth); })
    );
  }

  register(request: RegisterRequest): Observable<AuthResponse> {
    return this.api.post<AuthResponse>('auth/register', request).pipe(tap(r => this.setSession(r)));
  }

  login(request: PasswordLoginRequest): Observable<AuthResponse> {
    return this.api.post<AuthResponse>('auth/login', request).pipe(tap(r => this.setSession(r)));
  }

  forgotPassword(request: ForgotPasswordRequest): Observable<void> {
    return this.api.post<void>('auth/password/forgot', request);
  }

  resetPassword(request: ResetPasswordRequest): Observable<void> {
    return this.api.post<void>('auth/password/reset', request);
  }

  logout(allDevices = false): void {
    this.api.post('auth/logout', { allDevices }, { silent: true, skipLoading: true }).subscribe({ error: () => undefined });
    this.clear();
    this.notify.info('common.loggedOut');
    void this.router.navigate(this.language.link(''));
  }

  /** Refreshes the current user (e.g. after role change or profile edit). */
  reloadUser(): Observable<CurrentUserDto> {
    return this.api.get<CurrentUserDto>('auth/me', undefined, { silent: true }).pipe(tap(u => this.user.set(u)));
  }

  // ---------------- Token refresh ----------------

  /**
   * Rotates the refresh cookie and returns the new access token (null when the session is gone).
   * All callers during an in-flight refresh share the same request.
   */
  refresh(): Observable<string | null> {
    if (this.refreshInFlight$) return this.refreshInFlight$;

    const context = new HttpContext().set(SKIP_AUTH_REFRESH, true).set(SILENT_ERROR, true).set(SKIP_LOADING, true);
    this.refreshInFlight$ = this.http.post<ApiResponse<AuthResponse>>(`${this.base}/auth/refresh`, {}, { context, withCredentials: true }).pipe(
      map(response => {
        this.setSession(response.data!);
        return response.data!.accessToken;
      }),
      catchError((error: unknown) => {
        // Only a rejected token ends the session. Offline, 429 or a server hiccup keep it: the next refresh retries.
        const status = error instanceof HttpErrorResponse ? error.status : 0;
        if (status === 400 || status === 401 || status === 403) this.clear();
        return of(null);
      }),
      finalize(() => (this.refreshInFlight$ = null)),
      shareReplay({ bufferSize: 1, refCount: false })
    );
    return this.refreshInFlight$;
  }

  /** The refresh failed while the user was working: inform and send to login (keeping the page to return to). */
  handleSessionExpired(wasSignedIn = this.isLoggedIn()): void {
    // The realtime "session revoked" event and a failing request can both detect the same expiry: report it once.
    const now = Date.now();
    if (now - this.expiredHandledAt < 5_000) return;
    this.expiredHandledAt = now;

    const hadSession = wasSignedIn;
    this.clear();
    if (!hadSession) return;
    this.notify.warn('errors.sessionExpired');
    void this.router.navigate(this.language.link('auth/login'), { queryParams: { returnUrl: this.router.url } });
  }

  /**
   * For actions that need an account (favorite, contact, report...): returns true when signed in,
   * otherwise sends the visitor to login and brings them back to the current page afterwards.
   */
  requireLogin(): boolean {
    if (this.isLoggedIn()) return true;
    void this.router.navigate(this.language.link('auth/login'), { queryParams: { returnUrl: this.router.url } });
    return false;
  }

  hasSession(): boolean {
    return this.token() !== null || !!this.storage.get(SESSION_FLAG);
  }

  private setSession(response: AuthResponse): void {
    this.token.set(response.accessToken);
    this.user.set(response.user);
    this.storage.set(SESSION_FLAG, '1');
  }

  private clear(): void {
    this.token.set(null);
    this.user.set(null);
    this.storage.remove(SESSION_FLAG);
  }
}
