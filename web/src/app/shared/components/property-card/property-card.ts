import { NgOptimizedImage } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingCardDto } from '../../../core/api/models';
import { LanguageService } from '../../../core/i18n/language.service';
import { FavoritesService } from '../../../core/services/favorites.service';
import { LocalizePipe } from '../../pipes/localize.pipe';
import { RelativeTimePipe } from '../../pipes/relative-time.pipe';
import { Icon } from '../../ui/icon/icon';
import { VerifiedBadge } from '../../ui/verified-badge/verified-badge';
import { PriceDisplay } from '../price-display/price-display';

/**
 * Listing card (grid or list). Photo first, price right under it, key specs as chips.
 * Built with logical properties only, so the same markup works in RTL and LTR.
 */
@Component({
  selector: 're-property-card',
  imports: [RouterLink, NgOptimizedImage, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon, VerifiedBadge, PriceDisplay],
  templateUrl: './property-card.html',
  styleUrl: './property-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(mouseenter)': 'hovered.emit(listing().id)',
    '(mouseleave)': 'hovered.emit(null)'
  }
})
export class PropertyCard {
  protected readonly favorites = inject(FavoritesService);
  protected readonly language = inject(LanguageService);

  readonly listing = input.required<ListingCardDto>();
  readonly layout = input<'grid' | 'list'>('grid');
  /** First cards of a page: load the image eagerly (LCP). */
  readonly priority = input(false);
  /** Highlighted from the map. */
  readonly active = input(false);
  /** Emits the id on hover (map highlights the marker). */
  readonly hovered = output<string | null>();

  protected readonly link = computed(() => ['listings', `${this.listing().referenceNumber}-${this.listing().slug}`]);
  protected readonly isFavorite = computed(() => this.favorites.isFavorite(this.listing().id));
  protected readonly location = computed(() => {
    const l = this.listing();
    return l.neighborhood ? `${l.neighborhood}${this.language.lang() === 'ar' ? '، ' : ', '}${l.city}` : l.city;
  });

  protected toggleFavorite(event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    this.favorites.toggle(this.listing().id);
  }
}
