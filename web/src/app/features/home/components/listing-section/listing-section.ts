import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Params, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingCardDto } from '../../../../core/api/models';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { SkeletonCard } from '../../../../shared/ui/skeleton-card/skeleton-card';

/** Titled row of listings: horizontal swipe on phones, grid on larger screens. items = null → skeletons. */
@Component({
  selector: 're-listing-section',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, PropertyCard, SkeletonCard, EmptyState, Icon],
  templateUrl: './listing-section.html',
  styleUrl: './listing-section.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ListingSection {
  readonly titleKey = input.required<string>();
  readonly subtitleKey = input<string | null>(null);
  readonly emptyKey = input('components.emptyState.defaultTitle');
  readonly items = input<ListingCardDto[] | null>(null);
  readonly viewAllParams = input<Params>({});
  /** Mark the first cards as LCP candidates. */
  readonly priority = input(false);
  /** Hide the whole section when there is nothing (e.g. no featured listings). */
  readonly hideWhenEmpty = input(false);

  protected readonly placeholders = [1, 2, 3, 4];
}
