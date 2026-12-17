import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../../../../shared/ui/icon/icon';

/** Right pane on wide screens when no conversation is open. */
@Component({
  selector: 're-no-conversation',
  imports: [TranslocoPipe, Icon],
  template: `
    <div class="empty">
      <span class="badge"><re-icon name="chat" [size]="28" /></span>
      <h2>{{ 'messages.thread.select' | transloco }}</h2>
      <p>{{ 'messages.thread.selectText' | transloco }}</p>
    </div>
  `,
  styles: `
    :host { display: grid; flex: 1; place-items: center; padding: 2rem; }
    .empty { display: grid; justify-items: center; gap: 0.5rem; max-width: 22rem; text-align: center; }
    .badge { display: grid; place-items: center; width: 4rem; height: 4rem; border-radius: 50%; background: var(--primary-soft); color: var(--primary); }
    h2 { font-size: 1.0625rem; font-weight: 700; }
    p { color: var(--muted); font-size: 0.875rem; }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class NoConversation {}
