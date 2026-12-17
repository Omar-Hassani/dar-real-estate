import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingCardDto } from '../../../../core/api/models';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { SkeletonCard } from '../../../../shared/ui/skeleton-card/skeleton-card';

/** Same city, type and offer, price within ±25% (from the API). Swipeable row on phones, grid on desktop. */
@Component({
  selector: 're-similar-listings',
  imports: [TranslocoPipe, PropertyCard, SkeletonCard],
  templateUrl: './similar-listings.html',
  styleUrl: './similar-listings.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SimilarListings {
  /** null = loading */
  readonly listings = input<ListingCardDto[] | null>(null);
  protected readonly placeholders = [1, 2, 3, 4];
}
