import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { CurrencyService } from '../../../../../core/services/currency.service';

export interface BarItem {
  key: string;
  /** Already translated */
  label: string;
  value: number;
}

/**
 * Horizontal bars for one measure (single hue — magnitude, not identity): 14px bars growing from the
 * start edge, 4px rounded data end, value at the tip, hover / focus tooltip with the share of the total.
 */
@Component({
  selector: 're-bar-list',
  imports: [TranslocoPipe],
  templateUrl: './bar-list.html',
  styleUrl: './bar-list.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class BarList {
  private readonly currency = inject(CurrencyService);

  readonly items = input.required<BarItem[]>();
  readonly color = input('var(--chart-1)');
  /** Accessible name */
  readonly title = input('');

  protected readonly active = signal<string | null>(null);

  private readonly max = computed(() => Math.max(1, ...this.items().map(i => i.value)));
  private readonly total = computed(() => this.items().reduce((a, b) => a + b.value, 0));

  protected readonly rows = computed(() => this.items().map(i => ({
    ...i,
    percent: (i.value / this.max()) * 100,
    text: this.currency.number(i.value),
    share: this.total() ? this.currency.number((i.value / this.total()) * 100, 0) : '0'
  })));
}
