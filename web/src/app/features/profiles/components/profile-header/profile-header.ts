import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { RatingStars } from '../../../../shared/ui/rating-stars/rating-stars';
import { VerifiedBadge } from '../../../../shared/ui/verified-badge/verified-badge';

export interface ProfileStat {
  label: string;
  value: string;
}

/** Top of an advertiser / agency page: picture, name, badges, short facts and actions (projected). */
@Component({
  selector: 're-profile-header',
  imports: [Avatar, RatingStars, VerifiedBadge],
  templateUrl: './profile-header.html',
  styleUrl: './profile-header.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ProfileHeader {
  readonly name = input.required<string>();
  readonly image = input<string | null | undefined>(null);
  readonly kind = input<'user' | 'agency'>('user');
  readonly verified = input(false);
  readonly subtitle = input<string | null>(null);
  readonly ratingAverage = input(0);
  readonly ratingCount = input(0);
  readonly stats = input<ProfileStat[]>([]);
}
