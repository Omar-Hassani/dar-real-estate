import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingDetailsDto } from '../../../../core/api/models';
import { CurrencyService } from '../../../../core/services/currency.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingContactService } from '../../data-access/listing-contact.service';

/** Phones / tablets: price + Call + WhatsApp always reachable at the bottom (the side panel is far down there). */
@Component({
  selector: 're-contact-bar',
  imports: [TranslocoPipe, Icon],
  templateUrl: './contact-bar.html',
  styleUrl: './contact-bar.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ContactBar {
  protected readonly contact = inject(ListingContactService);
  private readonly currency = inject(CurrencyService);

  readonly listing = input.required<ListingDetailsDto>();

  protected readonly price = computed(() => this.currency.format(this.listing().price));
}
