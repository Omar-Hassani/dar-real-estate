import { HttpErrorResponse } from '@angular/common/http';
import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { HubConnection, HubConnectionState } from '@microsoft/signalr';
import { firstValueFrom, Observable, Subscription, tap } from 'rxjs';
import { ApiService } from '../api/api.service';
import {
  ChatUnreadDto, ConversationDto, ConversationFilter, ConversationListItemDto, CursorPage, MessageDto, MessagesDeliveredDto,
  MessagesPage, MessagesReadDto, PresenceDto, SendMessageRequest, TypingDto
} from '../api/models';
import { AuthService } from '../auth/auth.service';
import { HubConnectionFactory, HubError, parseHubError } from '../realtime/hub-connection.factory';
import { NetworkService } from '../services/network.service';
import { PlatformService } from '../services/platform.service';

/** A message as shown in the thread: server messages, plus my unsent ones (with <code>pending</code>). */
export interface ChatMessage extends MessageDto {
  pending?: PendingState;
}

export interface PendingState {
  status: 'sending' | 'failed';
  /** Translated reason when the server refused it (link not allowed, blocked...). */
  error?: string;
  /** Connection problems are retried automatically; refusals are not. */
  retryable: boolean;
  /** Image upload progress 0-100. */
  progress?: number;
  file?: File;
}

export interface ThreadState {
  conversation: ConversationDto | null;
  messages: ChatMessage[];
  loaded: boolean;
  failed: boolean;
  hasMoreBefore: boolean;
  loadingOlder: boolean;
  presence: PresenceDto | null;
  typing: boolean;
}

export type ChatConnectionState = 'off' | 'connecting' | 'connected' | 'reconnecting';

const PAGE = 30;
const INBOX_PAGE = 20;
const TYPING_RESEND_MS = 3_000;
const TYPING_IDLE_MS = 4_000;
const TYPING_EXPIRES_MS = 6_000;
export const MAX_MESSAGE_LENGTH = 2000;
export const MAX_IMAGE_MB = 10;

const emptyThread = (): ThreadState => ({
  conversation: null, messages: [], loaded: false, failed: false, hasMoreBefore: false, loadingOlder: false, presence: null, typing: false
});

/**
 * Chat state and the ChatHub connection (design D1: connected only while a messages screen is open).
 * - Sending is optimistic: the bubble appears at once with a client id; the server's ack (or the REST fallback when the
 *   socket is down) replaces it. Retries are safe because the server deduplicates by clientMessageId.
 * - After a reconnect the open thread catches up with ?after=, the inbox reloads, and unsent messages are retried.
 * - Read receipts are sent only while the conversation is on screen and the tab is visible.
 */
@Injectable({ providedIn: 'root' })
export class ChatService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly hubs = inject(HubConnectionFactory);
  private readonly network = inject(NetworkService);
  private readonly platform = inject(PlatformService);
  private readonly transloco = inject(TranslocoService);

  private connection: HubConnection | null = null;
  private users = 0;
  private restartTimer: ReturnType<typeof setTimeout> | null = null;
  private typingSentAt = 0;
  private typingIdle: ReturnType<typeof setTimeout> | null = null;
  private readonly typingExpiry = new Map<string, ReturnType<typeof setTimeout>>();
  /** In-flight inbox requests (cancelled by a newer filter / search). */
  private inboxRequest: Subscription | null = null;
  private moreRequest: Subscription | null = null;
  /** Listing attached to an unsent "share listing" bubble (kept for retries). */
  private readonly sharedListingOf = new Map<string, string>();

  readonly connectionState = signal<ChatConnectionState>('off');
  readonly me = computed(() => this.auth.user()?.id ?? null);

  // ---- inbox ----
  readonly filter = signal<ConversationFilter>('All');
  readonly query = signal('');
  readonly conversations = signal<ConversationListItemDto[] | null>(null);
  readonly inboxFailed = signal(false);
  readonly nextCursor = signal<string | null>(null);
  readonly loadingMore = signal(false);
  readonly unread = signal<ChatUnreadDto>({ totalUnread: 0, conversations: 0, alert: null });

  // ---- threads ----
  private readonly threads = signal<Record<string, ThreadState>>({});
  readonly activeId = signal<string | null>(null);
  readonly active = computed(() => {
    const id = this.activeId();
    return id ? (this.threads()[id] ?? null) : null;
  });

  constructor() {
    if (!this.platform.isBrowser) return;

    // Signed out, or another account (a token refresh can switch A → B when another tab signed in as B with the
    // shared refresh cookie): drop everything, so B never sees A's conversations.
    let previousUser: string | null = null;
    effect(() => {
      const userId = this.me();
      untracked(() => {
        if (previousUser && previousUser !== userId) {
          const users = this.users;
          this.reset();
          // Screens still open re-attach for the new account.
          if (userId && users > 0) {
            this.users = users;
            void this.connect();
            this.loadConversations();
          }
        }
        previousUser = userId;
      });
    });

    // Back online: unsent messages go out.
    effect(() => {
      if (this.network.online()) untracked(() => this.retryPending());
    });

    this.platform.document?.addEventListener('visibilitychange', () => {
      const id = this.activeId();
      if (id && this.isVisible()) this.markRead(id);
    });
  }

  // =====================================================================================
  // Connection (reference-counted by the messages screens)
  // =====================================================================================

  attach(): void {
    if (!this.platform.isBrowser) return;
    this.users++;
    if (this.users === 1) void this.connect();
  }

  detach(): void {
    if (!this.platform.isBrowser) return;
    this.users = Math.max(0, this.users - 1);
    if (this.users === 0) void this.disconnect();
  }

  private async connect(): Promise<void> {
    if (this.connection || !this.auth.isLoggedIn()) return;
    const connection = this.hubs.create('/hubs/chat');
    this.connection = connection;
    this.registerHandlers(connection);

    connection.onreconnecting(() => this.connectionState.set('reconnecting'));
    connection.onreconnected(() => {
      this.connectionState.set('connected');
      void this.resync();
    });
    connection.onclose(() => {
      // Automatic reconnect gave up (or the server closed the socket): keep trying while a screen needs it.
      if (this.connection !== connection) return;
      this.connectionState.set(this.users > 0 ? 'reconnecting' : 'off');
      if (this.users > 0) this.scheduleRestart();
    });

    this.connectionState.set('connecting');
    try {
      await connection.start();
      if (this.connection !== connection) return; // detached meanwhile
      this.connectionState.set('connected');
      await this.resync();
    } catch {
      if (this.connection === connection) {
        this.connectionState.set('reconnecting');
        this.scheduleRestart();
      }
    }
  }

  private scheduleRestart(): void {
    if (this.restartTimer) return;
    this.restartTimer = setTimeout(() => {
      this.restartTimer = null;
      const stale = this.connection;
      this.connection = null;
      void stale?.stop();
      if (this.users > 0) void this.connect();
    }, 5_000);
  }

  private async disconnect(): Promise<void> {
    if (this.restartTimer) clearTimeout(this.restartTimer);
    this.restartTimer = null;
    const connection = this.connection;
    this.connection = null;
    this.connectionState.set('off');
    await connection?.stop();
  }

  private get connected(): boolean {
    return this.connection?.state === HubConnectionState.Connected;
  }

  private registerHandlers(c: HubConnection): void {
    c.on('MessageReceived', (m: MessageDto) => this.onMessage(m));
    c.on('MessagesDelivered', (e: MessagesDeliveredDto) => this.onDelivered(e));
    c.on('MessagesRead', (e: MessagesReadDto) => this.onRead(e));
    c.on('TypingChanged', (e: TypingDto) => this.onTyping(e));
    c.on('PresenceChanged', (p: PresenceDto) => this.onPresence(p));
    c.on('ConversationUpdated', (item: ConversationListItemDto) => this.upsertConversation(normalizeItem(item)));
    c.on('ConversationRemoved', (e: { conversationId: string }) => this.onRemoved(e.conversationId));
  }

  /** After (re)connecting: inbox, open thread catch-up + groups, unsent messages. */
  private async resync(): Promise<void> {
    this.loadConversations();
    this.refreshUnread();
    const id = this.activeId();
    if (id) {
      const thread = this.threads()[id];
      if (thread?.loaded) await this.catchUp(id);
      await this.join(id);
    }
    this.retryPending();
  }

  // =====================================================================================
  // Inbox
  // =====================================================================================

  /**
   * First page for the current filter / search. A newer call cancels the request still in flight (and any "older"
   * page), so a slow earlier response can never overwrite the list of the current tab or search.
   */
  loadConversations(): void {
    this.inboxRequest?.unsubscribe();
    this.moreRequest?.unsubscribe();
    this.loadingMore.set(false);
    this.inboxRequest = this.api.get<CursorPage<ConversationListItemDto>>('conversations',
      { filter: this.filter(), q: this.query().trim() || null, limit: INBOX_PAGE }, { skipLoading: true, silent: true })
      .subscribe({
        next: page => {
          this.inboxFailed.set(false);
          this.conversations.set(page.items.map(normalizeItem));
          this.nextCursor.set(page.nextCursor ?? null);
        },
        error: () => this.inboxFailed.set(true)
      });
  }

  loadMoreConversations(): void {
    const cursor = this.nextCursor();
    if (!cursor || this.loadingMore()) return;
    this.loadingMore.set(true);
    this.moreRequest = this.api.get<CursorPage<ConversationListItemDto>>('conversations',
      { filter: this.filter(), q: this.query().trim() || null, limit: INBOX_PAGE, cursor }, { skipLoading: true })
      .subscribe({
        next: page => {
          this.conversations.update(list => [...(list ?? []), ...page.items.map(normalizeItem).filter(i => !list?.some(c => c.id === i.id))]);
          this.nextCursor.set(page.nextCursor ?? null);
          this.loadingMore.set(false);
        },
        error: () => this.loadingMore.set(false)
      });
  }

  setFilter(filter: ConversationFilter): void {
    if (this.filter() === filter) return;
    this.filter.set(filter);
    this.conversations.set(null);
    this.loadConversations();
  }

  setQuery(query: string): void {
    this.query.set(query);
    this.loadConversations();
  }

  refreshUnread(): void {
    if (!this.auth.isLoggedIn()) return;
    this.api.get<ChatUnreadDto>('conversations/unread-count', undefined, { skipLoading: true, silent: true })
      .subscribe({ next: u => this.unread.set({ ...u, alert: null }), error: () => undefined });
  }

  /** From the NotificationHub (account-wide badge, works outside the messages page). */
  setUnread(unread: ChatUnreadDto): void {
    this.unread.set(unread);
  }

  private upsertConversation(item: ConversationListItemDto): void {
    const list = this.conversations();
    if (list === null) return;
    const belongs = this.filter() === 'Archived' ? item.isArchived : !item.isArchived &&
      (this.filter() !== 'Unread' || item.unreadCount > 0 || item.id === this.activeId());
    const rest = list.filter(c => c.id !== item.id);
    this.conversations.set(belongs ? sortInbox([item, ...rest]) : rest);
  }

  private onRemoved(id: string): void {
    this.conversations.update(list => list?.filter(c => c.id !== id) ?? null);
    this.threads.update(all => {
      const { [id]: _removed, ...rest } = all;
      return rest;
    });
  }

  // =====================================================================================
  // Threads
  // =====================================================================================

  /** The conversation is on screen. */
  open(id: string): void {
    const previous = this.activeId();
    if (previous && previous !== id) void this.leave(previous);
    this.activeId.set(id);

    const thread = this.threads()[id];
    if (!thread?.loaded) this.loadThread(id);
    else this.markRead(id);
    void this.join(id);
  }

  close(id: string): void {
    if (this.activeId() !== id) return;
    this.stopTyping(id);
    void this.leave(id);
    this.activeId.set(null);
  }

  thread(id: string): ThreadState | null {
    return this.threads()[id] ?? null;
  }

  private loadThread(id: string): void {
    this.patch(id, t => ({ ...t, failed: false }));
    this.api.get<ConversationDto>(`conversations/${id}`, undefined, { silent: true, skipLoading: true }).subscribe({
      next: conversation => this.patch(id, t => ({ ...t, conversation })),
      error: () => this.patch(id, t => ({ ...t, failed: true, loaded: true }))
    });
    this.api.get<MessagesPage>(`conversations/${id}/messages`, { limit: PAGE }, { silent: true, skipLoading: true }).subscribe({
      next: page => {
        this.patch(id, t => ({
          ...t,
          loaded: true,
          hasMoreBefore: page.hasMoreBefore,
          // Keep my unsent bubbles (composed before the history arrived).
          messages: mergeMessages(page.items.map(normalizeMessage), t.messages.filter(m => m.pending))
        }));
        this.markRead(id);
      },
      error: () => this.patch(id, t => ({ ...t, failed: true, loaded: true }))
    });
  }

  retryThread(id: string): void {
    this.loadThread(id);
  }

  loadOlder(id: string): void {
    const thread = this.threads()[id];
    const first = thread?.messages.find(m => !m.pending);
    if (!thread || !first || !thread.hasMoreBefore || thread.loadingOlder) return;
    this.patch(id, t => ({ ...t, loadingOlder: true }));
    this.api.get<MessagesPage>(`conversations/${id}/messages`, { before: first.id, limit: PAGE }, { silent: true, skipLoading: true })
      .subscribe({
        next: page => this.patch(id, t => ({
          ...t, loadingOlder: false, hasMoreBefore: page.hasMoreBefore,
          messages: mergeMessages(page.items.map(normalizeMessage), t.messages)
        })),
        error: () => this.patch(id, t => ({ ...t, loadingOlder: false }))
      });
  }

  /** After a reconnect: everything newer than the last stored message. */
  private async catchUp(id: string): Promise<void> {
    for (let guard = 0; guard < 10; guard++) {
      const last = [...(this.threads()[id]?.messages ?? [])].reverse().find(m => !m.pending);
      if (!last) return;
      try {
        const page = await firstValueFrom(this.api.get<MessagesPage>(`conversations/${id}/messages`,
          { after: last.id, limit: 100 }, { silent: true, skipLoading: true }));
        this.patch(id, t => ({ ...t, messages: mergeMessages(t.messages, page.items.map(normalizeMessage)) }));
        if (!page.hasMoreAfter) break;
      } catch {
        return;
      }
    }
    this.markRead(id);
  }

  private async join(id: string): Promise<void> {
    if (!this.connected) return;
    try {
      const presence = await this.connection!.invoke<PresenceDto>('JoinConversation', id);
      this.patch(id, t => ({ ...t, presence: normalizePresence(presence) }));
    } catch {
      /* not a participant / connection lost: the REST data still shows */
    }
  }

  private async leave(id: string): Promise<void> {
    if (!this.connected) return;
    try {
      await this.connection!.invoke('LeaveConversation', id);
    } catch {
      /* ignore */
    }
  }

  // =====================================================================================
  // Sending
  // =====================================================================================

  send(conversationId: string, body: string, sharedListingId?: string): void {
    const text = body.trim();
    if (!text && !sharedListingId) return;
    this.stopTyping(conversationId);
    const message = this.optimistic(conversationId, sharedListingId ? 'ListingShare' : 'Text', text || null);
    if (sharedListingId) this.sharedListingOf.set(message.clientMessageId, sharedListingId);
    void this.deliver(message);
  }

  sendImage(conversationId: string, file: File, caption?: string): string | null {
    if (!file.type.startsWith('image/')) return 'messages.composer.notImage';
    if (file.size > MAX_IMAGE_MB * 1024 * 1024) return 'messages.composer.imageTooLarge';
    const message = this.optimistic(conversationId, 'Image', caption?.trim() || null);
    const preview = URL.createObjectURL(file);
    message.attachment = { url: preview, thumbnailUrl: preview, width: null, height: null } as unknown as MessageDto['attachment'];
    message.pending = { status: 'sending', retryable: true, progress: 0, file };
    this.patchMessage(conversationId, message.clientMessageId, () => message);
    void this.deliver(message);
    return null;
  }

  /** Manual retry of a failed bubble. */
  retry(message: ChatMessage): void {
    if (!message.pending) return;
    this.patchMessage(message.conversationId, message.clientMessageId,
      m => ({ ...m, pending: { ...m.pending!, status: 'sending', error: undefined } }));
    void this.deliver(this.findMessage(message.conversationId, message.clientMessageId) ?? message);
  }

  discard(message: ChatMessage): void {
    if (!message.pending) return;
    if (message.pending.file && message.attachment) URL.revokeObjectURL(message.attachment.url);
    this.patch(message.conversationId, t => ({ ...t, messages: t.messages.filter(m => m.clientMessageId !== message.clientMessageId) }));
  }

  private optimistic(conversationId: string, type: ChatMessage['type'], body: string | null): ChatMessage {
    const clientMessageId = crypto.randomUUID();
    const message: ChatMessage = {
      id: clientMessageId,
      conversationId,
      clientMessageId,
      senderId: this.me() ?? '',
      type,
      body,
      attachment: null,
      sharedListing: null,
      createdAt: new Date().toISOString(),
      deliveredAt: null,
      readAt: null,
      pending: { status: 'sending', retryable: true }
    };
    this.patch(conversationId, t => ({ ...t, messages: [...t.messages, message] }));
    return message;
  }

  private async deliver(message: ChatMessage): Promise<void> {
    const { conversationId, clientMessageId } = message;
    const request: SendMessageRequest = {
      clientMessageId, body: message.body, sharedListingId: this.sharedListingOf.get(clientMessageId) ?? null
    };
    try {
      let stored: MessageDto;
      if (message.pending?.file) {
        stored = await this.upload(message, message.pending.file);
      } else if (this.connected) {
        stored = await this.connection!.invoke<MessageDto>('SendMessage', conversationId, request);
      } else {
        // REST fallback while the socket is down; same idempotency key.
        stored = await firstValueFrom(this.api.post<MessageDto>(`conversations/${conversationId}/messages`, request,
          { silent: true, skipLoading: true }));
      }
      if (message.pending?.file && message.attachment) URL.revokeObjectURL(message.attachment.url);
      this.sharedListingOf.delete(clientMessageId);
      this.patchMessage(conversationId, clientMessageId, () => normalizeMessage(stored));
    } catch (error) {
      const refusal = parseHubError(error) ?? httpRefusal(error);
      this.patchMessage(conversationId, clientMessageId, m => ({
        ...m,
        pending: {
          ...m.pending!,
          status: 'failed',
          retryable: !refusal,
          error: refusal?.message ?? this.transloco.translate('messages.thread.notSent')
        }
      }));
    }
  }

  private upload(message: ChatMessage, file: File): Promise<MessageDto> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('clientMessageId', message.clientMessageId);
    if (message.body) form.append('caption', message.body);
    return new Promise((resolve, reject) => {
      this.api.upload<MessageDto>(`conversations/${message.conversationId}/messages/image`, form, 'POST', { silent: true })
        .subscribe({
          next: event => {
            if (event.result) resolve(event.result);
            else this.patchMessage(message.conversationId, message.clientMessageId,
              m => ({ ...m, pending: { ...m.pending!, progress: event.progress } }));
          },
          error: reject
        });
    });
  }

  private retryPending(): void {
    for (const thread of Object.values(this.threads())) {
      for (const message of thread.messages) {
        if (message.pending?.status === 'failed' && message.pending.retryable) this.retry(message);
      }
    }
  }

  // =====================================================================================
  // Receipts and typing
  // =====================================================================================

  /** Marks the open conversation as read (only when it is on screen and the tab is visible). */
  markRead(id: string): void {
    if (this.activeId() !== id || !this.isVisible()) return;
    const me = this.me();
    const thread = this.threads()[id];
    const lastIncoming = [...(thread?.messages ?? [])].reverse().find(m => !m.pending && m.senderId !== me);
    if (!lastIncoming || lastIncoming.readAt) {
      this.clearUnread(id);
      return;
    }

    const now = new Date().toISOString();
    this.patch(id, t => ({
      ...t, messages: t.messages.map(m => (m.senderId !== me && !m.pending && !m.readAt ? { ...m, readAt: now, deliveredAt: m.deliveredAt ?? now } : m))
    }));
    this.clearUnread(id);

    const done = this.connected
      ? this.connection!.invoke('MarkRead', id, lastIncoming.id)
      : firstValueFrom(this.api.post(`conversations/${id}/read`, { upToMessageId: lastIncoming.id }, { silent: true, skipLoading: true }));
    void Promise.resolve(done).catch(() => undefined);
  }

  private clearUnread(id: string): void {
    const item = this.conversations()?.find(c => c.id === id);
    if (!item?.unreadCount) return;
    this.unread.update(u => ({
      ...u, totalUnread: Math.max(0, u.totalUnread - item.unreadCount), conversations: Math.max(0, u.conversations - 1)
    }));
    this.conversations.update(list => list?.map(c => (c.id === id ? { ...c, unreadCount: 0 } : c)) ?? null);
  }

  /** Call on every keystroke; sends "typing" at most every 3 s and "stopped" after 4 s of silence. */
  typing(id: string): void {
    if (!this.connected) return;
    const now = Date.now();
    if (now - this.typingSentAt > TYPING_RESEND_MS) {
      this.typingSentAt = now;
      void this.connection!.invoke('Typing', id, true).catch(() => undefined);
    }
    if (this.typingIdle) clearTimeout(this.typingIdle);
    this.typingIdle = setTimeout(() => this.stopTyping(id), TYPING_IDLE_MS);
  }

  stopTyping(id: string): void {
    if (this.typingIdle) clearTimeout(this.typingIdle);
    this.typingIdle = null;
    if (!this.typingSentAt) return;
    this.typingSentAt = 0;
    if (this.connected) void this.connection!.invoke('Typing', id, false).catch(() => undefined);
  }

  // =====================================================================================
  // Conversation actions
  // =====================================================================================

  /** Opens (or creates) the conversation about a listing; resolves to its id. */
  start(listingId: string): Observable<ConversationDto> {
    return this.api.post<ConversationDto>('conversations', { listingId }, { silent: true });
  }

  setArchived(id: string, archived: boolean): Observable<void> {
    const request = archived ? this.api.post<void>(`conversations/${id}/archive`) : this.api.delete<void>(`conversations/${id}/archive`);
    return request.pipe(tap(() => {
      this.patch(id, t => (t.conversation ? { ...t, conversation: { ...t.conversation, isArchived: archived } } : t));
      const item = this.conversations()?.find(c => c.id === id);
      if (item) this.upsertConversation({ ...item, isArchived: archived });
    }));
  }

  deleteForMe(id: string): Observable<void> {
    return this.api.delete<void>(`conversations/${id}`).pipe(tap(() => this.onRemoved(id)));
  }

  setBlocked(id: string, userId: string, blocked: boolean): Observable<void> {
    const request = blocked ? this.api.post<void>(`users/${userId}/block`) : this.api.delete<void>(`users/${userId}/block`);
    return request.pipe(tap(() => this.patch(id, t => (t.conversation
      ? { ...t, presence: blocked ? null : t.presence, conversation: { ...t.conversation, blockedByMe: blocked, canReply: !blocked } }
      : t))));
  }

  // =====================================================================================
  // Hub events
  // =====================================================================================

  private onMessage(raw: MessageDto): void {
    const message = normalizeMessage(raw);
    const id = message.conversationId;
    if (this.threads()[id]?.loaded) {
      this.patch(id, t => ({ ...t, typing: message.senderId === this.me() ? t.typing : false, messages: mergeMessages(t.messages, [message]) }));
    }
    if (message.senderId === this.me()) return;

    if (this.activeId() === id && this.isVisible()) {
      this.markRead(id);
    } else if (this.connected) {
      void this.connection!.invoke('MarkDelivered', [message.id]).catch(() => undefined);
    }
  }

  private onDelivered(e: MessagesDeliveredDto): void {
    const ids = new Set(e.messageIds);
    this.patch(e.conversationId, t => ({
      ...t, messages: t.messages.map(m => (ids.has(m.id) && !m.deliveredAt ? { ...m, deliveredAt: e.deliveredAt } : m))
    }), false);
    this.patchLastMessageState(e.conversationId, m => (ids.has(m.id) && m.state === 'Sent' ? 'Delivered' : m.state));
  }

  private onRead(e: MessagesReadDto): void {
    if (e.readerId === this.me()) return;
    const upTo = Date.parse(e.upTo);
    this.patch(e.conversationId, t => ({
      ...t,
      messages: t.messages.map(m => (!m.pending && m.senderId !== e.readerId && !m.readAt && Date.parse(m.createdAt) <= upTo
        ? { ...m, readAt: e.readAt, deliveredAt: m.deliveredAt ?? e.readAt } : m))
    }), false);
    this.patchLastMessageState(e.conversationId, m => (m.senderId !== e.readerId && Date.parse(m.at) <= upTo ? 'Read' : m.state));
  }

  private onTyping(e: TypingDto): void {
    if (e.userId === this.me()) return;
    this.patch(e.conversationId, t => ({ ...t, typing: e.isTyping }), false);
    const pending = this.typingExpiry.get(e.conversationId);
    if (pending) clearTimeout(pending);
    if (e.isTyping) {
      // The "stopped" event can be lost (tab closed): expire it anyway.
      this.typingExpiry.set(e.conversationId, setTimeout(() => this.patch(e.conversationId, t => ({ ...t, typing: false }), false), TYPING_EXPIRES_MS));
    }
  }

  private onPresence(p: PresenceDto): void {
    const presence = normalizePresence(p);
    this.threads.update(all => {
      const next = { ...all };
      for (const [id, t] of Object.entries(all)) {
        if (t.conversation?.otherUser.id === presence.userId) next[id] = { ...t, presence };
      }
      return next;
    });
  }

  // =====================================================================================
  // State helpers
  // =====================================================================================

  private patch(id: string, fn: (t: ThreadState) => ThreadState, create = true): void {
    this.threads.update(all => {
      const current = all[id];
      if (!current && !create) return all;
      return { ...all, [id]: fn(current ?? emptyThread()) };
    });
  }

  private patchMessage(conversationId: string, clientMessageId: string, fn: (m: ChatMessage) => ChatMessage): void {
    this.patch(conversationId, t => {
      const index = t.messages.findIndex(m => m.clientMessageId === clientMessageId);
      if (index < 0) return t; // discarded or the conversation was removed meanwhile
      const updated = fn(t.messages[index]);
      // The server copy of my message may already be there (MessageReceived raced the ack): keep one.
      const others = t.messages.filter((m, i) => i !== index && !(m.id === updated.id && !m.pending));
      return { ...t, messages: mergeMessages(others, [updated]) };
    });
  }

  private findMessage(conversationId: string, clientMessageId: string): ChatMessage | undefined {
    return this.threads()[conversationId]?.messages.find(m => m.clientMessageId === clientMessageId);
  }

  private patchLastMessageState(id: string, fn: (m: NonNullable<ConversationListItemDto['lastMessage']>) => NonNullable<ConversationListItemDto['lastMessage']>['state']): void {
    this.conversations.update(list => list?.map(c => (c.id === id && c.lastMessage
      ? { ...c, lastMessage: { ...c.lastMessage, state: fn(c.lastMessage) } } : c)) ?? null);
  }

  private isVisible(): boolean {
    return this.platform.document?.visibilityState !== 'hidden';
  }

  private reset(): void {
    void this.disconnect();
    this.inboxRequest?.unsubscribe();
    this.moreRequest?.unsubscribe();
    this.users = 0;
    this.threads.set({});
    this.activeId.set(null);
    this.conversations.set(null);
    this.nextCursor.set(null);
    this.unread.set({ totalUnread: 0, conversations: 0, alert: null });
  }
}

// =====================================================================================
// Pure helpers
// =====================================================================================

/** The API omits null values; give the optional fields explicit nulls so templates can rely on them. */
function normalizeMessage(m: MessageDto): ChatMessage {
  return { ...m, body: m.body ?? null, attachment: m.attachment ?? null, sharedListing: m.sharedListing ?? null,
    deliveredAt: m.deliveredAt ?? null, readAt: m.readAt ?? null };
}

function normalizeItem(c: ConversationListItemDto): ConversationListItemDto {
  return { ...c, lastMessage: c.lastMessage ?? null };
}

function normalizePresence(p: PresenceDto): PresenceDto {
  return { ...p, lastSeenAt: p.lastSeenAt ?? null };
}

/** Chronological, one entry per server id (or client id while pending). */
function mergeMessages(base: ChatMessage[], incoming: ChatMessage[]): ChatMessage[] {
  const byKey = new Map<string, ChatMessage>();
  for (const m of [...base, ...incoming]) {
    if (!m.id) continue;
    const key = m.pending ? `c:${m.clientMessageId}` : `s:${m.id}`;
    // A stored message replaces the optimistic bubble with the same client id.
    if (!m.pending) byKey.delete(`c:${m.clientMessageId}`);
    else if ([...byKey.values()].some(x => !x.pending && x.clientMessageId === m.clientMessageId)) continue;
    byKey.set(key, m);
  }
  return [...byKey.values()].sort((a, b) => {
    // Unsent messages stay at the bottom, in the order they were written.
    if (!!a.pending !== !!b.pending) return a.pending ? 1 : -1;
    return Date.parse(a.createdAt) - Date.parse(b.createdAt);
  });
}

function sortInbox(list: ConversationListItemDto[]): ConversationListItemDto[] {
  return [...list].sort((a, b) => Date.parse(b.lastMessage?.at ?? '0') - Date.parse(a.lastMessage?.at ?? '0'));
}

/** A 4xx from the REST fallback = the server refused the message (don't retry); 0 / 5xx = connection problem. */
function httpRefusal(error: unknown): HubError | null {
  if (!(error instanceof HttpErrorResponse) || error.status < 400 || error.status >= 500 || error.status === 408) return null;
  const body = error.error as { message?: string; errors?: { code?: string }[] } | null;
  return { code: body?.errors?.[0]?.code ?? String(error.status), message: body?.message ?? error.message };
}
