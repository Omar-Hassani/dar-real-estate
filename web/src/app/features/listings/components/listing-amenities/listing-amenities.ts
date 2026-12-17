import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';
import { AmenityCategory, ListingDetailsDto } from '../../../../core/api/models';
import { Icon } from '../../../../shared/ui/icon/icon';

type Amenity = ListingDetailsDto['amenities'][number];

const CATEGORY_ORDER: AmenityCategory[] = ['Interior', 'Building', 'Exterior', 'Security', 'Services'];

/** Amenities grouped by category (interior, building, exterior, security, services). */
@Component({
  selector: 're-listing-amenities',
  imports: [TranslocoPipe, Icon],
  templateUrl: './listing-amenities.html',
  styleUrl: './listing-amenities.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ListingAmenities {
  readonly amenities = input.required<Amenity[]>();

  protected readonly groups = computed(() => {
    const byCategory = new Map<AmenityCategory, Amenity[]>();
    for (const a of this.amenities()) {
      const list = byCategory.get(a.category) ?? [];
      list.push(a);
      byCategory.set(a.category, list);
    }
    return CATEGORY_ORDER.filter(c => byCategory.has(c)).map(category => ({ category, items: byCategory.get(category)! }));
  });
}
