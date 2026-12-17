import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ListingDetailsDto } from '../../../../core/api/models';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { Icon } from '../../../../shared/ui/icon/icon';
import { RatingStars } from '../../../../shared/ui/rating-stars/rating-stars';
import { VerifiedBadge } from '../../../../shared/ui/verified-badge/verified-badge';

/** Who published the listing: an agency (logo + agency page) or an individual (public profile). */
@Component({
  selector: 're-advertiser-card',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Avatar, Icon, RatingStars, VerifiedBadge],
  templateUrl: './advertiser-card.html',
  styleUrl: './advertiser-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdvertiserCard {
  readonly owner = input.required<ListingDetailsDto['owner']>();
  readonly agency = input<ListingDetailsDto['agency'] | null | undefined>(null);

  protected readonly name = computed(() => this.agency()?.name ?? this.owner().fullName);
  protected readonly image = computed(() => this.agency()?.logoUrl ?? this.owner().avatarUrl ?? null);
  protected readonly verified = computed(() => this.agency()?.isVerified ?? this.owner().isVerified);
  protected readonly link = computed(() => {
    const agency = this.agency();
    return agency ? ['agencies', agency.slug] : ['users', this.owner().id];
  });
  protected readonly memberSince = computed(() => new Date(this.owner().memberSince).getFullYear());
}
