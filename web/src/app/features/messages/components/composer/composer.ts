import { ChangeDetectionStrategy, Component, computed, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { MAX_MESSAGE_LENGTH } from '../../../../core/chat/chat.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { Icon } from '../../../../shared/ui/icon/icon';

const MAX_ROWS_HEIGHT = 160; // px, ~6 lines; then the textarea scrolls
const QUICK_REPLIES = ['available', 'price', 'visit', 'details'] as const;

/**
 * Message input: grows with the text, Enter sends on keyboards with a pointer (phones insert a new line),
 * photo button, character counter near the limit, quick replies for an empty conversation.
 */
@Component({
  selector: 're-composer',
  imports: [TranslocoPipe, Icon],
  templateUrl: './composer.html',
  styleUrl: './composer.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Composer {
  private readonly platform = inject(PlatformService);

  readonly quickReplies = input(false);
  readonly send = output<string>();
  readonly image = output<File>();
  readonly typing = output<void>();

  private readonly textarea = viewChild.required<ElementRef<HTMLTextAreaElement>>('box');

  protected readonly max = MAX_MESSAGE_LENGTH;
  protected readonly replies = QUICK_REPLIES;
  protected readonly text = signal('');
  protected readonly length = computed(() => this.text().length);
  protected readonly canSend = computed(() => this.text().trim().length > 0 && this.length() <= this.max);
  protected readonly showCounter = computed(() => this.length() > this.max * 0.8);

  protected onInput(value: string): void {
    this.text.set(value);
    this.resize();
    if (value.trim()) this.typing.emit();
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing) return;
    // Touch keyboards: Enter is a new line (the send button is right there).
    if (this.platform.window?.matchMedia('(pointer: coarse)').matches) return;
    event.preventDefault();
    this.submit();
  }

  protected submit(): void {
    if (!this.canSend()) return;
    this.send.emit(this.text());
    this.text.set('');
    const box = this.textarea().nativeElement;
    box.value = '';
    this.resize();
    box.focus();
  }

  protected quick(text: string): void {
    this.send.emit(text);
  }

  protected onFile(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = ''; // the same photo can be picked again after a failure
    if (file) this.image.emit(file);
  }

  /** Focus from the parent (after opening a conversation). */
  focus(): void {
    this.textarea().nativeElement.focus({ preventScroll: true });
  }

  private resize(): void {
    const box = this.textarea().nativeElement;
    box.style.height = 'auto';
    box.style.height = `${Math.min(box.scrollHeight, MAX_ROWS_HEIGHT)}px`;
  }
}
