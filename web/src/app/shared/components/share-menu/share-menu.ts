import { ChangeDetectionStrategy, Component, computed, inject, input, viewChild } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Popover, PopoverModule } from 'primeng/popover';
import { LanguageService } from '../../../core/i18n/language.service';
import { NotifyService } from '../../../core/services/notify.service';
import { PlatformService } from '../../../core/services/platform.service';
import { Icon } from '../../ui/icon/icon';

interface ShareTarget { key: string; icon: string; href: string }

/**
 * Share button: the native share sheet on phones (navigator.share), otherwise a small menu with
 * WhatsApp / Telegram / Facebook / X and "copy link". WhatsApp first: it is how Syrians share listings.
 */
@Component({
  selector: 're-share-menu',
  imports: [TranslocoPipe, PopoverModule, Icon],
  templateUrl: './share-menu.html',
  styleUrl: './share-menu.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ShareMenu {
  private readonly platform = inject(PlatformService);
  private readonly language = inject(LanguageService);
  private readonly notify = inject(NotifyService);

  /** Path without the language prefix, e.g. "/listings/100245-apartment-for-rent". */
  readonly path = input.required<string>();
  readonly title = input('');
  /** Icon-only round button (gallery overlay) or button with label. */
  readonly iconOnly = input(false);

  private readonly popover = viewChild.required(Popover);

  /** Absolute URL of the current origin (works on any domain / port, not only the configured site URL). */
  protected readonly url = computed(() => {
    const origin = this.platform.window?.location.origin ?? '';
    return `${origin}/${this.language.lang()}${this.path()}`;
  });

  protected readonly targets = computed<ShareTarget[]>(() => {
    const url = encodeURIComponent(this.url());
    const text = encodeURIComponent(this.title());
    return [
      { key: 'whatsapp', icon: 'whatsapp', href: `https://wa.me/?text=${text}%20${url}` },
      { key: 'telegram', icon: 'send', href: `https://t.me/share/url?url=${url}&text=${text}` },
      { key: 'facebook', icon: 'globe', href: `https://www.facebook.com/sharer/sharer.php?u=${url}` },
      { key: 'x', icon: 'x', href: `https://x.com/intent/post?url=${url}&text=${text}` }
    ];
  });

  protected async share(event: Event): Promise<void> {
    const nav = this.platform.window?.navigator;
    if (nav?.share && this.isTouch()) {
      try {
        await nav.share({ title: this.title(), url: this.url() });
        return;
      } catch (error) {
        // AbortError = the user closed the sheet: nothing to do.
        if ((error as DOMException)?.name === 'AbortError') return;
      }
    }
    this.popover().toggle(event);
  }

  protected async copy(): Promise<void> {
    try {
      await this.platform.window?.navigator.clipboard.writeText(this.url());
      this.notify.success('common.copied');
    } catch {
      this.notify.error('components.share.copyFailed');
    }
    this.popover().hide();
  }

  protected close(): void {
    this.popover().hide();
  }

  /** Desktop browsers also expose navigator.share (Windows share dialog) — the menu is nicer there. */
  private isTouch(): boolean {
    return this.platform.window?.matchMedia('(pointer: coarse)').matches ?? false;
  }
}
