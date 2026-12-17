import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingDetailsDto, PriceIndicator } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingContactService } from '../../data-access/listing-contact.service';
import { AdvertiserCard } from '../advertiser-card/advertiser-card';

const INDICATOR_TONE: Record<PriceIndicator, 'good' | 'fair' | 'high'> = {
  GreatDeal: 'good', BelowMarket: 'good', Fair: 'fair', AboveMarket: 'high', Overpriced: 'high'
};

/**
 * Side panel (sticky on desktop): price in both currencies, market indicator, contact buttons and the
 * advertiser. The owner sees their listing's statistics and an "edit" button instead.
 */
@Component({
  selector: 're-contact-panel',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, PriceDisplay, Icon, AdvertiserCard],
  templateUrl: './contact-panel.html',
  styleUrl: './contact-panel.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ContactPanel {
  protected readonly contact = inject(ListingContactService);
  protected readonly auth = inject(AuthService);
  protected readonly currency = inject(CurrencyService);

  readonly listing = input.required<ListingDetailsDto>();
  readonly report = output<void>();

  protected readonly tone = computed(() => {
    const indicator = this.listing().priceIndicator;
    return indicator ? INDICATOR_TONE[indicator] : null;
  });

  protected readonly canContact = computed(() => this.listing().status === 'Published' && !this.listing().isOwner);
}
