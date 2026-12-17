import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ConversationFilter, ConversationListItemDto } from '../../../../core/api/models';
import { ChatService } from '../../../../core/chat/chat.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { inboxTime } from '../../chat-format';

const SEARCH_DEBOUNCE_MS = 300;

/** Inbox: filter (all / unread / archived), search, conversations newest first, "older" button. */
@Component({
  selector: 're-conversation-list',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Avatar, EmptyState, Icon],
  templateUrl: './conversation-list.html',
  styleUrl: './conversation-list.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ConversationList {
  protected readonly chat = inject(ChatService);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);

  readonly activeId = input<string | null>(null);

  protected readonly filters: ConversationFilter[] = ['All', 'Unread', 'Archived'];
  protected readonly placeholders = [1, 2, 3, 4, 5];
  protected readonly me = this.chat.me;

  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly items = computed(() => {
    // Re-render the times when the language changes.
    this.language.lang();
    return this.chat.conversations();
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.searchTimer && clearTimeout(this.searchTimer));
  }

  protected onSearch(value: string): void {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.chat.setQuery(value), SEARCH_DEBOUNCE_MS);
  }

  protected time(item: ConversationListItemDto): string {
    return item.lastMessage
      ? inboxTime(item.lastMessage.at, this.language.locale(), this.transloco.translate('messages.thread.yesterday'))
      : '';
  }

  /** Text of the last message line: the body, or "Photo" / "Shared a listing". */
  protected preview(item: ConversationListItemDto): string {
    const last = item.lastMessage;
    if (!last) return '';
    if (last.preview) return last.preview;
    if (last.type === 'Image') return this.transloco.translate('messages.inbox.photo');
    if (last.type === 'ListingShare') return this.transloco.translate('messages.inbox.listing');
    return '';
  }
}
