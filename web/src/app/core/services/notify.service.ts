import { inject, Injectable } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { MessageService } from 'primeng/api';

/** Toasts. Pass a translation key (translated here) or an already-translated text from the API. */
@Injectable({ providedIn: 'root' })
export class NotifyService {
  private readonly messages = inject(MessageService);
  private readonly transloco = inject(TranslocoService);

  success(keyOrText: string, params?: Record<string, unknown>): void { this.show('success', keyOrText, params); }
  info(keyOrText: string, params?: Record<string, unknown>): void { this.show('info', keyOrText, params); }
  warn(keyOrText: string, params?: Record<string, unknown>): void { this.show('warn', keyOrText, params); }
  error(keyOrText: string, params?: Record<string, unknown>): void { this.show('error', keyOrText, params, 6000); }

  /** Removes the visible toasts (e.g. when a panel that shows the same information opens). */
  clear(): void { this.messages.clear('app'); }

  /** Live notification (already translated by the server): bold title + text. */
  notice(title: string, body?: string | null): void {
    this.messages.add({ severity: 'info', summary: title, detail: body ?? '', life: 6000, key: 'app' });
  }

  private show(severity: string, keyOrText: string, params?: Record<string, unknown>, life = 4000): void {
    // Keys look like "a.b"; API messages are sentences.
    const isKey = /^[a-zA-Z]+(\.[a-zA-Z0-9]+)+$/.test(keyOrText);
    const detail = isKey ? this.transloco.translate(keyOrText, params) : keyOrText;
    this.messages.add({ severity, detail, life, key: 'app' });
  }
}
