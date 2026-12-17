import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../icon/icon';

/** Green check badge for verified advertisers / agencies. Compact = icon only (with accessible label). */
@Component({
  selector: 're-verified-badge',
  imports: [TranslocoPipe, Icon],
  templateUrl: './verified-badge.html',
  styleUrl: './verified-badge.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class VerifiedBadge {
  readonly kind = input<'user' | 'agency'>('user');
  readonly compact = input(false);
}
