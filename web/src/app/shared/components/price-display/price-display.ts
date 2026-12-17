import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { OfferType, PriceDto, RentPeriod } from '../../../core/api/models';
import { CurrencyService } from '../../../core/services/currency.service';

/**
 * Price in the user's chosen currency (USD / new SYP) with the other currency below.
 * Reacts instantly to the currency switcher and to the live exchange rate.
 */
@Component({
  selector: 're-price-display',
  imports: [TranslocoPipe],
  templateUrl: './price-display.html',
  styleUrl: './price-display.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class PriceDisplay {
  private readonly currency = inject(CurrencyService);

  readonly price = input.required<PriceDto>();
  readonly offerType = input<OfferType | null>(null);
  readonly rentPeriod = input<RentPeriod | null>(null);
  readonly negotiable = input(false);
  readonly size = input<'sm' | 'md' | 'lg'>('md');
  /** Show the converted amount on a second line. */
  readonly showSecondary = input(true);

  protected readonly formatted = computed(() => this.currency.format(this.price()));
  protected readonly isRent = computed(() => this.offerType() === 'Rent' && !!this.rentPeriod());
}
