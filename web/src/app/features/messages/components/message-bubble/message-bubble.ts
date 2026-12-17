import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ChatMessage } from '../../../../core/chat/chat.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';
import { clockTime } from '../../chat-format';

/** One message: text, photo or shared listing, with time and (for mine) ✓ / ✓✓ / read / sending / failed. */
@Component({
  selector: 're-message-bubble',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, PriceDisplay, Icon],
  templateUrl: './message-bubble.html',
  styleUrl: './message-bubble.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.mine]': 'mine()' }
})
export class MessageBubble {
  private readonly language = inject(LanguageService);

  readonly message = input.required<ChatMessage>();
  readonly mine = input(false);
  readonly retry = output<ChatMessage>();
  readonly discard = output<ChatMessage>();

  protected readonly time = computed(() => clockTime(this.message().createdAt, this.language.locale()));

  /** Reserves the photo's box before it loads (no jump while scrolling). */
  protected readonly ratio = computed(() => {
    const a = this.message().attachment;
    return a?.width && a.height ? `${a.width} / ${a.height}` : '4 / 3';
  });

  protected readonly state = computed<'sending' | 'failed' | 'sent' | 'delivered' | 'read'>(() => {
    const m = this.message();
    if (m.pending) return m.pending.status;
    if (m.readAt) return 'read';
    if (m.deliveredAt) return 'delivered';
    return 'sent';
  });
}
