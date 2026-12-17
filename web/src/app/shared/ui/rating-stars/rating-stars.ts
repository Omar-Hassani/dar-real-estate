import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { CurrencyService } from '../../../core/services/currency.service';
import { Icon } from '../icon/icon';

/** Read-only rating: "★ 4.6 (12 ratings)" or "No ratings yet". */
@Component({
  selector: 're-rating-stars',
  imports: [TranslocoPipe, Icon],
  templateUrl: './rating-stars.html',
  styleUrl: './rating-stars.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class RatingStars {
  private readonly currency = inject(CurrencyService);

  readonly value = input(0);
  readonly count = input(0);

  protected readonly text = computed(() => this.currency.number(this.value(), 1));
}
