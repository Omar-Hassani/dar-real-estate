import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

/** The 14 governorates as search shortcuts (also good internal links for SEO). */
@Component({
  selector: 're-governorates-grid',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './governorates-grid.html',
  styleUrl: './governorates-grid.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class GovernoratesGrid {
  protected readonly reference = inject(ReferenceDataService);
}
