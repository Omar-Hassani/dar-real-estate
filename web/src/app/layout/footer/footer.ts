import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ReferenceDataService } from '../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../core/services/currency.service';
import { LocalizePipe } from '../../shared/pipes/localize.pipe';
import { Logo } from '../../shared/ui/logo/logo';

@Component({
  selector: 're-footer',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Logo],
  templateUrl: './footer.html',
  styleUrl: './footer.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Footer {
  private readonly currency = inject(CurrencyService);
  protected readonly reference = inject(ReferenceDataService);
  protected readonly year = new Date().getFullYear();

  /** Live parallel-market rate: the number every Syrian user checks. */
  protected readonly rate = computed(() => {
    const r = this.currency.usdToSyp();
    return r ? this.currency.number(r, 2) : null;
  });

  /** First 8 governorates as quick search links (SEO-friendly internal links). */
  protected readonly governorates = computed(() => this.reference.governorates().slice(0, 8));
}
