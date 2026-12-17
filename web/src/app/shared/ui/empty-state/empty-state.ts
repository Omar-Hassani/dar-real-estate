import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon, IconName } from '../icon/icon';

/** Friendly empty / error state. Title and text are translation keys; actions are projected. */
@Component({
  selector: 're-empty-state',
  imports: [TranslocoPipe, Icon],
  templateUrl: './empty-state.html',
  styleUrl: './empty-state.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class EmptyState {
  readonly icon = input<IconName>('search');
  readonly title = input('components.emptyState.defaultTitle');
  readonly text = input<string | null>('components.emptyState.defaultText');
  readonly params = input<Record<string, unknown>>({});
}
