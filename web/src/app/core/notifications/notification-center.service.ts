import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { HubConnection } from '@microsoft/signalr';
import { Observable, tap } from 'rxjs';
import { ApiService } from '../api/api.service';
import {
  ChatUnreadDto, NotificationDto, NotificationSettingsDto, NotificationType, NotificationUnreadDto, PagedResult,
  UpdateNotificationSettingsRequest
} from '../api/models';
import { AuthService } from '../auth/auth.service';
import { ChatService } from '../chat/chat.service';
import { LanguageService } from '../i18n/language.service';
import { IconName } from '../../shared/ui/icon/icon';
import { HubConnectionFactory } from '../realtime/hub-connection.factory';
import { NotifyService } from '../services/notify.service';
import { PlatformService } from '../services/platform.service';

const BELL_SIZE = 8;

/** Icon per notification type (bell, notifications page). */
export const NOTIFICATION_ICONS: Record<NotificationType, IconName> = {
  System: 'info', NewMessage: 'chat', ListingApproved: 'circle-check', ListingRejected: 'alert',
  ListingExpiringSoon: 'clock', ListingExpired: 'clock', SavedSearchMatch: 'bookmark', PriceDrop: 'tag',
  ViewingRequestUpdate: 'calendar', PaymentUpdate: 'banknote', NewReview: 'star', VerificationUpdate: 'badge-check',
  ReportUpdate: 'flag', WeeklyDigest: 'mail'
};

/**
 * Account-wide realtime (design D1): the NotificationHub is connected for as long as the user is signed in, in every tab.
 * - Bell: unread count + latest items, live.
 * - Chat badge and "new message" toast / sound (the ChatHub is only open on the messages page).
 * - SessionRevoked (ban, sign out everywhere, password reset): re-validate the refresh token; sign out if it is gone.
 * Being connected here is also what makes the user "online" for the people they chat with.
 */
@Injectable({ providedIn: 'root' })
export class NotificationCenter {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly hubs = inject(HubConnectionFactory);
  private readonly chat = inject(ChatService);
  private readonly platform = inject(PlatformService);
  private readonly notify = inject(NotifyService);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);

  private connection: HubConnection | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;
  private audio: AudioContext | null = null;

  readonly unread = signal(0);
  /** Latest items for the bell (null = not loaded yet). */
  readonly recent = signal<NotificationDto[] | null>(null);
  readonly soundEnabled = signal(true);
  readonly connected = signal(false);
  /** The bell panel is open: it shows new items live, so no toast on top of it. */
  readonly bellOpen = signal(false);
  readonly hasUnread = computed(() => this.unread() > 0);
  /** Every notification pushed by the server (new or merged), for screens that show a live list. */
  readonly lastReceived = signal<NotificationDto | null>(null);

  constructor() {
    if (!this.platform.isBrowser) return;
    // Start / stop with the session. Another account (token refresh after a sign-in in another tab) restarts:
    // the hub connection and the bell must belong to the new user, not keep the previous one's state.
    let previousUser: string | null = null;
    effect(() => {
      const userId = this.auth.user()?.id ?? null;
      untracked(() => {
        const switched = previousUser !== null && userId !== null && previousUser !== userId;
        previousUser = userId;
        if (!userId) void this.stop();
        else if (switched) void this.stop().then(() => this.start());
        else void this.start();
      });
    });
  }

  // =====================================================================================
  // Connection
  // =====================================================================================

  private async start(): Promise<void> {
    if (this.connection) return;
    const connection = this.hubs.create('/hubs/notifications');
    this.connection = connection;

    connection.on('NotificationReceived', (n: NotificationDto) => this.onNotification(normalize(n)));
    connection.on('NotificationUnreadCountChanged', (u: NotificationUnreadDto) => this.unread.set(u.count));
    connection.on('ChatUnreadCountChanged', (u: ChatUnreadDto) => this.onChatUnread(u));
    connection.on('SessionRevoked', () => this.onSessionRevoked());
    connection.onreconnected(() => {
      this.connected.set(true);
      this.refreshCounts();
    });
    connection.onreconnecting(() => this.connected.set(false));
    connection.onclose(() => {
      this.connected.set(false);
      if (this.connection === connection && this.auth.isLoggedIn()) this.scheduleRestart();
    });

    this.refreshCounts();
    this.loadSettings();
    try {
      await connection.start();
      if (this.connection === connection) this.connected.set(true);
    } catch {
      if (this.connection === connection) this.scheduleRestart();
    }
  }

  private scheduleRestart(): void {
    if (this.retryTimer) return;
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      const stale = this.connection;
      this.connection = null;
      void stale?.stop();
      if (this.auth.isLoggedIn()) void this.start();
    }, 10_000);
  }

  private async stop(): Promise<void> {
    if (this.retryTimer) clearTimeout(this.retryTimer);
    this.retryTimer = null;
    const connection = this.connection;
    this.connection = null;
    this.connected.set(false);
    this.unread.set(0);
    this.recent.set(null);
    await connection?.stop();
  }

  private refreshCounts(): void {
    this.api.get<NotificationUnreadDto>('notifications/unread-count', undefined, { silent: true, skipLoading: true })
      .subscribe({ next: u => this.unread.set(u.count), error: () => undefined });
    this.chat.refreshUnread();
    if (this.recent() !== null) this.loadRecent();
  }

  // =====================================================================================
  // Hub events
  // =====================================================================================

  private onNotification(n: NotificationDto): void {
    this.lastReceived.set(n);
    // A merged item (same id, Count + 1) moves back to the top.
    this.recent.update(list => (list === null ? null : [n, ...list.filter(x => x.id !== n.id)].slice(0, BELL_SIZE)));
    // Chat has its own toast (with the conversation check) from ChatUnreadCountChanged.
    if (n.type !== 'NewMessage' && !this.bellOpen()) this.notify.notice(n.title, n.body);
  }

  private onChatUnread(unread: ChatUnreadDto): void {
    this.chat.setUnread({ ...unread, alert: unread.alert ?? null });
    const alert = unread.alert;
    if (!alert || alert.senderId === this.auth.user()?.id) return;

    // Already reading that conversation: nothing to announce.
    const visible = this.platform.document?.visibilityState !== 'hidden';
    if (visible && this.chat.activeId() === alert.conversationId) return;

    const preview = alert.preview
      ?? this.transloco.translate(alert.type === 'Image' ? 'notifications.chat.photo' : 'notifications.chat.listing');
    if (visible && !this.bellOpen()) this.notify.notice(this.transloco.translate('notifications.chat.newFrom', { name: alert.senderName }), preview);
    if (this.soundEnabled()) this.ding();
  }

  private onSessionRevoked(): void {
    // The current device may still hold a valid refresh token (password changed here); others are signed out.
    this.auth.refresh().subscribe(token => {
      if (!token && !this.auth.hasSession()) this.auth.handleSessionExpired(true);
    });
  }

  // =====================================================================================
  // Bell / page actions
  // =====================================================================================

  loadRecent(): void {
    this.api.get<PagedResult<NotificationDto>>('notifications', { pageSize: BELL_SIZE }, { silent: true, skipLoading: true })
      .subscribe({ next: page => this.recent.set(page.items.map(normalize)), error: () => this.recent.set([]) });
  }

  page(page: number, pageSize: number, unreadOnly: boolean, type: NotificationType | null): Observable<PagedResult<NotificationDto>> {
    return this.api.get<PagedResult<NotificationDto>>('notifications', { page, pageSize, unreadOnly: unreadOnly || null, type });
  }

  markRead(n: NotificationDto): void {
    if (n.isRead) return;
    this.patch(n.id, { isRead: true });
    this.unread.update(c => Math.max(0, c - 1));
    this.api.post(`notifications/${n.id}/read`, undefined, { silent: true, skipLoading: true }).subscribe({ error: () => undefined });
  }

  markAllRead(): Observable<void> {
    return this.api.post<void>('notifications/read-all').pipe(tap(() => {
      this.unread.set(0);
      this.recent.update(list => list?.map(n => ({ ...n, isRead: true })) ?? null);
    }));
  }

  remove(n: NotificationDto): Observable<void> {
    return this.api.delete<void>(`notifications/${n.id}`).pipe(tap(() => {
      this.recent.update(list => list?.filter(x => x.id !== n.id) ?? null);
      if (!n.isRead) this.unread.update(c => Math.max(0, c - 1));
    }));
  }

  /** Marks as read and opens its page (link paths have no language prefix and may carry a query string). */
  open(n: NotificationDto): void {
    this.markRead(n);
    const path = n.linkPath ?? '/dashboard/notifications';
    void this.router.navigateByUrl(`/${this.language.lang()}${path.startsWith('/') ? path : `/${path}`}`);
  }

  // =====================================================================================
  // Settings
  // =====================================================================================

  getSettings(): Observable<NotificationSettingsDto> {
    return this.api.get<NotificationSettingsDto>('notifications/settings').pipe(tap(s => this.soundEnabled.set(s.soundEnabled)));
  }

  saveSettings(request: UpdateNotificationSettingsRequest): Observable<NotificationSettingsDto> {
    return this.api.put<NotificationSettingsDto>('notifications/settings', request).pipe(tap(s => this.soundEnabled.set(s.soundEnabled)));
  }

  private loadSettings(): void {
    this.api.get<NotificationSettingsDto>('notifications/settings', undefined, { silent: true, skipLoading: true })
      .subscribe({ next: s => this.soundEnabled.set(s.soundEnabled), error: () => undefined });
  }

  private patch(id: string, change: Partial<NotificationDto>): void {
    this.recent.update(list => list?.map(n => (n.id === id ? { ...n, ...change } : n)) ?? null);
  }

  /** Two soft tones (WebAudio: no file to download). Browsers allow it after the first user interaction. */
  private ding(): void {
    try {
      const Ctor = this.platform.window?.AudioContext;
      if (!Ctor) return;
      this.audio ??= new Ctor();
      const ctx = this.audio;
      void ctx.resume();
      [0, 0.14].forEach((offset, i) => {
        const osc = ctx.createOscillator();
        const gain = ctx.createGain();
        osc.type = 'sine';
        osc.frequency.value = i === 0 ? 880 : 1175;
        gain.gain.setValueAtTime(0.0001, ctx.currentTime + offset);
        gain.gain.exponentialRampToValueAtTime(0.12, ctx.currentTime + offset + 0.02);
        gain.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + offset + 0.25);
        osc.connect(gain).connect(ctx.destination);
        osc.start(ctx.currentTime + offset);
        osc.stop(ctx.currentTime + offset + 0.3);
      });
    } catch {
      /* audio unavailable: silent */
    }
  }
}

/** The API omits null fields. */
function normalize(n: NotificationDto): NotificationDto {
  return { ...n, body: n.body ?? null, linkPath: n.linkPath ?? null, data: (n.data as Record<string, unknown> | undefined) ?? null };
}
