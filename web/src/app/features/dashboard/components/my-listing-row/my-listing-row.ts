import { NgOptimizedImage } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { MyListingDto } from '../../../../core/api/models';
import { CurrencyService } from '../../../../core/services/currency.service';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

export type MyListingAction = 'renew' | 'close' | 'delete';

/** One of my listings: status, stats, expiry and the actions allowed in its status. */
@Component({
  selector: 're-my-listing-row',
  imports: [NgOptimizedImage, RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, PriceDisplay, Icon],
  templateUrl: './my-listing-row.html',
  styleUrl: './my-listing-row.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MyListingRow {
  protected readonly currency = inject(CurrencyService);

  readonly listing = input.required<MyListingDto>();
  /** First row: its photo is the largest thing on screen, load it first (set once, never changes). */
  readonly priority = input(false);
  /** Action in progress for this row (disables the buttons) */
  readonly busy = input(false);
  readonly action = output<MyListingAction>();

  protected readonly link = computed(() => ['listings', `${this.listing().referenceNumber}-${this.listing().slug}`]);
  protected readonly editLink = computed(() => ['dashboard', 'listings', this.listing().id, 'edit']);

  protected readonly editable = computed(() => ['Draft', 'Rejected', 'Published', 'PendingReview'].includes(this.listing().status));
  protected readonly submittable = computed(() => ['Draft', 'Rejected'].includes(this.listing().status));
  protected readonly closable = computed(() => this.listing().status === 'Published');

  /** Days until expiry for published listings (warning when ≤ 7). */
  protected readonly daysLeft = computed(() => {
    const l = this.listing();
    if (l.status !== 'Published' || !l.expiresAt) return null;
    return Math.max(0, Math.ceil((new Date(l.expiresAt).getTime() - Date.now()) / 864e5));
  });
}
