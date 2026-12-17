import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { AgencyCardDto } from '../../../core/api/models';
import { LocalizePipe } from '../../pipes/localize.pipe';
import { Avatar } from '../../ui/avatar/avatar';
import { Icon } from '../../ui/icon/icon';
import { RatingStars } from '../../ui/rating-stars/rating-stars';
import { VerifiedBadge } from '../../ui/verified-badge/verified-badge';

/** Verified agency (home strip, agencies directory). The whole card links to the agency page. */
@Component({
  selector: 're-agency-card',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Avatar, Icon, RatingStars, VerifiedBadge],
  templateUrl: './agency-card.html',
  styleUrl: './agency-card.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgencyCard {
  readonly agency = input.required<AgencyCardDto>();
  /** Shows the rating line (directory); the compact home strip hides it. */
  readonly showRating = input(false);
}
