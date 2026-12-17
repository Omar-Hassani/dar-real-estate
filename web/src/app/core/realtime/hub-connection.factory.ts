import { inject, Injectable } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HttpTransportType, IRetryPolicy, LogLevel, RetryContext } from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { LanguageService } from '../i18n/language.service';
import { environment } from '../../../environments/environment';

/** Error thrown by a hub method: same stable codes as the REST API (e.g. "Chat.Blocked"), message already translated. */
export interface HubError {
  code: string;
  message: string;
}

/**
 * Reads the {"code","message"} body the server puts in a HubException.
 * Returns null for transport errors (connection lost, timeout) — those are retried, business errors are not.
 */
export function parseHubError(error: unknown): HubError | null {
  const text = error instanceof Error ? error.message : String(error ?? '');
  const json = text.slice(text.indexOf('{'));
  if (!json.startsWith('{')) return null;
  try {
    const parsed = JSON.parse(json) as Partial<HubError>;
    return parsed.code && parsed.message ? { code: parsed.code, message: parsed.message } : null;
  } catch {
    return null;
  }
}

/** Reconnects quickly at first, then every ~30 s for as long as the user stays signed in. */
class SignedInRetryPolicy implements IRetryPolicy {
  private static readonly steps = [0, 2_000, 5_000, 10_000, 20_000];

  constructor(private readonly isSignedIn: () => boolean) {}

  nextRetryDelayInMilliseconds(context: RetryContext): number | null {
    if (!this.isSignedIn()) return null;
    const base = SignedInRetryPolicy.steps[context.previousRetryCount] ?? 30_000;
    return base + Math.floor(Math.random() * 1_000); // jitter: devices don't reconnect in lockstep after a server restart
  }
}

/** Seconds left before a JWT expires (0 when unreadable). */
function secondsLeft(token: string): number {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as { exp?: number };
    return payload.exp ? payload.exp - Date.now() / 1000 : 0;
  } catch {
    return 0;
  }
}

/**
 * Builds SignalR connections to the API hubs (production: same origin, /hubs/* is proxied like /api; see environment.hubBaseUrl).
 * - The access token is sent as ?access_token= (WebSockets can't carry headers) and refreshed before every
 *   (re)connect when it is about to expire: the server closes a connection whose token expired.
 * - ?lang= makes hub error messages come back in the UI language.
 */
@Injectable({ providedIn: 'root' })
export class HubConnectionFactory {
  private readonly auth = inject(AuthService);
  private readonly language = inject(LanguageService);

  create(path: '/hubs/chat' | '/hubs/notifications'): HubConnection {
    return new HubConnectionBuilder()
      .withUrl(`${environment.hubBaseUrl}${path}?lang=${this.language.lang()}`, {
        accessTokenFactory: () => this.freshToken(),
        transport: HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling
      })
      .withAutomaticReconnect(new SignedInRetryPolicy(() => this.auth.isLoggedIn()))
      .withServerTimeout(40_000)      // matches the server's ClientTimeoutInterval
      .withKeepAliveInterval(15_000)
      .configureLogging(LogLevel.Warning)
      .build();
  }

  private async freshToken(): Promise<string> {
    const current = this.auth.accessToken();
    if (current && secondsLeft(current) > 60) return current;
    const refreshed = await firstValueFrom(this.auth.refresh());
    if (!refreshed) throw new Error('Not signed in');
    return refreshed;
  }
}
