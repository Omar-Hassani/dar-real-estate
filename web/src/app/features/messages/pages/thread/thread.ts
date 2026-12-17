import {
  afterRenderEffect, ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, signal, untracked, viewChild
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { map, Observable } from 'rxjs';
import { ChatMessage, ChatService } from '../../../../core/chat/chat.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { ReportDialog } from '../../../../shared/components/report-dialog/report-dialog';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { dayKey, dayLabel } from '../../chat-format';
import { Composer } from '../../components/composer/composer';
import { MessageBubble } from '../../components/message-bubble/message-bubble';

type Row =
  | { kind: 'day'; key: string; label: { key?: 'today' | 'yesterday'; text?: string } }
  | { kind: 'message'; key: string; message: ChatMessage; mine: boolean };

/** Distance from the bottom (px) under which new messages scroll into view automatically. */
const STICK_TO_BOTTOM_PX = 120;
/** Distance from the top (px) that loads older messages. */
const LOAD_OLDER_PX = 80;

/** /dashboard/messages/:id — one conversation. */
@Component({
  selector: 're-thread',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Avatar, Icon, PriceDisplay, ReportDialog, Composer, MessageBubble],
  templateUrl: './thread.html',
  styleUrl: './thread.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'menuOpen.set(false)' }
})
export class Thread {
  protected readonly chat = inject(ChatService);
  protected readonly language = inject(LanguageService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly transloco = inject(TranslocoService);
  private readonly platform = inject(PlatformService);

  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly composer = viewChild(Composer);

  protected readonly id = toSignal(this.route.paramMap.pipe(map(p => p.get('id')!)), { requireSync: true });
  protected readonly state = computed(() => this.chat.thread(this.id()));
  protected readonly conversation = computed(() => this.state()?.conversation ?? null);
  protected readonly me = this.chat.me;

  protected readonly menuOpen = signal(false);
  protected readonly reportOpen = signal(false);
  protected readonly newBelow = signal(false);
  protected readonly busy = signal(false);

  /** Messages with a separator before each new day. */
  protected readonly rows = computed<Row[]>(() => {
    const locale = this.language.locale();
    const me = this.me();
    const rows: Row[] = [];
    let lastDay = '';
    for (const m of this.state()?.messages ?? []) {
      const day = dayKey(m.createdAt);
      if (day !== lastDay) {
        rows.push({ kind: 'day', key: `d:${day}`, label: dayLabel(m.createdAt, locale) });
        lastDay = day;
      }
      rows.push({ kind: 'message', key: m.pending ? `c:${m.clientMessageId}` : m.id, message: m, mine: m.senderId === me });
    }
    return rows;
  });

  protected readonly showQuickReplies = computed(() => {
    const s = this.state();
    return !!s?.loaded && s.messages.length === 0 && !!s.conversation?.isInitiator && !!s.conversation.canReply;
  });

  // Scroll bookkeeping (not signals: they must not trigger renders).
  private lastCount = 0;
  private lastId: string | null = null;
  private keepFromBottom: number | null = null;

  constructor() {
    // Open / close the conversation with the route.
    effect(onCleanup => {
      const id = this.id();
      untracked(() => {
        this.lastCount = 0;
        this.newBelow.set(false);
        this.menuOpen.set(false);
        this.chat.open(id);
      });
      onCleanup(() => this.chat.close(id));
    });

    // Removed from another tab / device (or deleted here): back to the inbox.
    effect(() => {
      const id = this.id();
      const state = this.state();
      const loadedBefore = untracked(() => this.lastId === id && this.lastCount > 0);
      if (state === null && loadedBefore) void this.router.navigate(this.language.link('dashboard/messages'));
    });

    afterRenderEffect(() => {
      const messages = this.state()?.messages ?? [];
      const el = this.scroller()?.nativeElement;
      if (!el) return;
      untracked(() => this.afterMessagesRendered(el, messages));
    });
  }

  private afterMessagesRendered(el: HTMLElement, messages: ChatMessage[]): void {
    const id = this.id();
    const count = messages.length;

    if (this.keepFromBottom !== null) {
      // Older page prepended: keep the same message under the reader's eyes.
      el.scrollTop = el.scrollHeight - this.keepFromBottom;
      this.keepFromBottom = null;
    } else if (this.lastId !== id || this.lastCount === 0) {
      el.scrollTop = el.scrollHeight; // first render of this conversation
      if (count > 0 && this.platform.window?.matchMedia('(pointer: fine)').matches) this.composer()?.focus();
    } else if (count > this.lastCount) {
      const last = messages[count - 1];
      const nearBottom = el.scrollHeight - el.scrollTop - el.clientHeight < STICK_TO_BOTTOM_PX + 200;
      if (nearBottom || last.senderId === this.me()) {
        el.scrollTo({ top: el.scrollHeight, behavior: 'smooth' });
        this.newBelow.set(false);
      } else {
        this.newBelow.set(true);
      }
    }
    this.lastId = id;
    this.lastCount = count;
  }

  protected onScroll(el: HTMLElement): void {
    if (el.scrollHeight - el.scrollTop - el.clientHeight < STICK_TO_BOTTOM_PX) this.newBelow.set(false);
    const state = this.state();
    if (el.scrollTop < LOAD_OLDER_PX && state?.hasMoreBefore && !state.loadingOlder) this.loadOlder();
  }

  protected loadOlder(): void {
    const el = this.scroller()?.nativeElement;
    if (el) this.keepFromBottom = el.scrollHeight - el.scrollTop;
    this.chat.loadOlder(this.id());
  }

  protected jumpToBottom(): void {
    const el = this.scroller()?.nativeElement;
    el?.scrollTo({ top: el.scrollHeight, behavior: 'smooth' });
    this.newBelow.set(false);
  }

  // ---- composer ----

  protected onSend(text: string): void {
    this.chat.send(this.id(), text);
  }

  protected onImage(file: File): void {
    const error = this.chat.sendImage(this.id(), file);
    if (error) this.notify.error(error);
  }

  protected onTyping(): void {
    this.chat.typing(this.id());
  }

  // ---- menu actions ----

  protected toggleArchive(): void {
    const c = this.conversation();
    if (!c || this.busy()) return;
    this.menuOpen.set(false);
    this.run(this.chat.setArchived(c.id, !c.isArchived), c.isArchived ? 'messages.thread.unarchived' : 'messages.thread.archived');
  }

  protected async toggleBlock(): Promise<void> {
    const c = this.conversation();
    if (!c || this.busy()) return;
    this.menuOpen.set(false);
    if (!c.blockedByMe) {
      const ok = await this.confirm.ask({
        title: 'messages.thread.confirmBlock.title', message: 'messages.thread.confirmBlock.text',
        acceptLabel: 'messages.thread.menu.block', params: { name: c.otherUser.name }, danger: true
      });
      if (!ok) return;
    }
    this.run(this.chat.setBlocked(c.id, c.otherUser.id, !c.blockedByMe), c.blockedByMe ? 'messages.thread.unblocked' : 'messages.thread.blocked');
  }

  protected report(): void {
    this.menuOpen.set(false);
    this.reportOpen.set(true);
  }

  protected async remove(): Promise<void> {
    const c = this.conversation();
    if (!c || this.busy()) return;
    this.menuOpen.set(false);
    const ok = await this.confirm.ask({
      title: 'messages.thread.confirmDelete.title', message: 'messages.thread.confirmDelete.text', danger: true
    });
    if (!ok) return;
    this.busy.set(true);
    this.chat.deleteForMe(c.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.notify.success('messages.thread.deleted');
        void this.router.navigate(this.language.link('dashboard/messages'));
      },
      error: () => this.busy.set(false)
    });
  }

  protected retry(m: ChatMessage): void {
    this.chat.retry(m);
  }

  protected discard(m: ChatMessage): void {
    this.chat.discard(m);
  }

  protected dayText(label: { key?: string; text?: string }): string {
    return label.key ? this.transloco.translate(`messages.thread.${label.key}`) : (label.text ?? '');
  }

  private run(request: Observable<void>, successKey: string): void {
    this.busy.set(true);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.notify.success(successKey);
      },
      error: () => this.busy.set(false)
    });
  }
}
