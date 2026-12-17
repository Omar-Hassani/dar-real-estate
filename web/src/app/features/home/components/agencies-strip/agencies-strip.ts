import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { AgencyCardDto } from '../../../../core/api/models';
import { AgencyCard } from '../../../../shared/components/agency-card/agency-card';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

@Component({
  selector: 're-agencies-strip',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon, AgencyCard],
  templateUrl: './agencies-strip.html',
  styleUrl: './agencies-strip.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgenciesStrip {
  readonly agencies = input<AgencyCardDto[] | null>(null);
  protected readonly placeholders = [1, 2, 3, 4];
}
