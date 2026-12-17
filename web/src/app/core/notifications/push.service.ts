import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom, of } from 'rxjs';
import { ApiService } from '../api/api.service';
import { AuthService } from '../auth/auth.service';
import { PlatformService } from '../services/platform.service';

interface PushConfig { enabled: boolean; publicKey: string | null }
export interface PushTestResult { sent: number; removed: number }

/**
 * What this browser can do:
 * unsupported   — no service worker / Notification API (or development mode, where the service worker is off)
 * server-off    — the server has no VAPID keys
 * ios-install   — iPhone / iPad: Web Push works only from the app installed on the home screen
 * denied        — the user blocked notifications for the site (only the browser settings can undo it)
 * off / on      — not subscribed / subscribed on this device
 */
export type PushState = 'loading' | 'unsupported' | 'server-off' | 'ios-install' | 'denied' | 'off' | 'on';

/**
 * Browser push on this device (Angular service worker + VAPID).
 * Signing out unsubscribes the browser, so a shared computer never shows the previous account's notifications;
 * the server drops the stale row at the next send (410 Gone).
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly swPush = inject(SwPush);
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly platform = inject(PlatformService);

  private readonly config = signal<PushConfig | null>(null);
  private readonly subscription = toSignal(this.platform.isBrowser && this.swPush.isEnabled ? this.swPush.subscription : of(null),
    { initialValue: null });
  private readonly permission = signal<NotificationPermission | 'unsupported'>('default');
  readonly busy = signal(false);

  readonly state = computed<PushState>(() => {
    const win = this.platform.window;
    if (!this.platform.isBrowser || !win || !('Notification' in win) || !this.swPush.isEnabled) {
      return this.isIosBrowserTab() ? 'ios-install' : 'unsupported';
    }
    const config = this.config();
    if (config === null) return 'loading';
    if (!config.enabled || !config.publicKey) return 'server-off';
    if (this.permission() === 'denied') return 'denied';
    return this.subscription() ? 'on' : 'off';
  });

  constructor() {
    if (!this.platform.isBrowser) return;
    const win = this.platform.window;
    this.permission.set(win && 'Notification' in win ? win.Notification.permission : 'unsupported');

    let previousUser: string | null = null;
    effect(() => {
      const userId = this.auth.user()?.id ?? null;
      untracked(() => {
        if (previousUser && !userId) void this.swPush.unsubscribe().catch(() => undefined);   // signed out
        else if (userId && userId !== previousUser) void this.refreshRegistration();          // signed in
        previousUser = userId;
      });
    });
  }

  /** Loads the server config (once). */
  load(): void {
    if (this.config() !== null || !this.platform.isBrowser) return;
    this.api.get<PushConfig>('push/vapid-public-key', undefined, { silent: true, skipLoading: true })
      .subscribe({ next: c => this.config.set(c), error: () => this.config.set({ enabled: false, publicKey: null }) });
  }

  /** Asks permission (if needed), subscribes the browser and registers it for the signed-in user. */
  async enable(): Promise<void> {
    const key = this.config()?.publicKey;
    if (!key || this.busy()) return;
    this.busy.set(true);
    try {
      const subscription = await this.swPush.requestSubscription({ serverPublicKey: key });
      await this.register(subscription);
    } finally {
      this.permission.set(this.platform.window?.Notification?.permission ?? 'default');
      this.busy.set(false);
    }
  }

  async disable(): Promise<void> {
    const current = this.subscription();
    if (!current || this.busy()) return;
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.delete('push/subscriptions', { silent: true }, { endpoint: current.endpoint })).catch(() => undefined);
      await this.swPush.unsubscribe();
    } finally {
      this.busy.set(false);
    }
  }

  test(): Promise<PushTestResult> {
    return firstValueFrom(this.api.post<PushTestResult>('push/test'));
  }

  /** A browser already subscribed (earlier visit, other account): bind it to the current user with fresh keys. */
  private async refreshRegistration(): Promise<void> {
    if (!this.swPush.isEnabled) return;
    const current = await firstValueFrom(this.swPush.subscription).catch(() => null);
    if (current) await this.register(current).catch(() => undefined);
  }

  private async register(subscription: PushSubscription): Promise<void> {
    const json = subscription.toJSON();
    await firstValueFrom(this.api.post('push/subscriptions', {
      endpoint: json.endpoint,
      keys: { p256dh: json.keys?.['p256dh'], auth: json.keys?.['auth'] },
      userAgent: this.platform.window?.navigator.userAgent.slice(0, 300) ?? null
    }, { silent: true, skipLoading: true }));
  }

  /** iOS Safari supports Web Push only for a site added to the home screen (standalone display mode). */
  private isIosBrowserTab(): boolean {
    const win = this.platform.window;
    if (!win) return false;
    const ios = /iPad|iPhone|iPod/.test(win.navigator.userAgent) || (win.navigator.platform === 'MacIntel' && win.navigator.maxTouchPoints > 1);
    return ios && !win.matchMedia('(display-mode: standalone)').matches;
  }
}
