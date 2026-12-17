import { ChangeDetectionStrategy, Component, DestroyRef, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { filter, map, startWith } from 'rxjs';
import { ChatService } from '../../../../core/chat/chat.service';
import { SeoService } from '../../../../core/services/seo.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ConversationList } from '../../components/conversation-list/conversation-list';

/**
 * /dashboard/messages — inbox and the open conversation side by side (phones: one at a time).
 * Holds the ChatHub connection for as long as it is mounted (design D1).
 */
@Component({
  selector: 're-messages-page',
  imports: [RouterOutlet, TranslocoPipe, Icon, ConversationList],
  templateUrl: './messages-page.html',
  styleUrl: './messages-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MessagesPage {
  protected readonly chat = inject(ChatService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  /** Id of the open conversation (from the child route), null on the inbox only. */
  protected readonly openId = toSignal(
    this.router.events.pipe(
      filter(e => e instanceof NavigationEnd),
      startWith(null),
      map(() => this.route.firstChild?.snapshot.paramMap.get('id') ?? null)),
    { initialValue: null });

  constructor() {
    inject(SeoService).set({ title: inject(TranslocoService).translate('messages.title'), noIndex: true });
    this.chat.attach();
    if (this.chat.conversations() === null) this.chat.loadConversations();
    this.chat.refreshUnread();
    inject(DestroyRef).onDestroy(() => this.chat.detach());
  }
}
