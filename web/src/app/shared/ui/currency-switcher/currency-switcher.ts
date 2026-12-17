import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { CurrencyService, DisplayCurrency } from '../../../core/services/currency.service';

/** Segmented USD | SYP toggle; the tooltip shows the live parallel-market rate. */
@Component({
  selector: 're-currency-switcher',
  imports: [TranslocoPipe],
  templateUrl: './currency-switcher.html',
  styleUrl: './currency-switcher.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class CurrencySwitcher {
  protected readonly currency = inject(CurrencyService);
  protected readonly options: DisplayCurrency[] = ['USD', 'SYP'];
  protected readonly rate = computed(() => {
    const r = this.currency.usdToSyp();
    return r ? this.currency.number(r, 2) : null;
  });
}
