import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, map, of } from 'rxjs';
import { ApiService } from '../../../core/api/api.service';
import { AgencyCardDto, SearchCountDto } from '../../../core/api/models';
import { ReferenceDataService } from '../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../core/services/currency.service';
import { SeoService } from '../../../core/services/seo.service';
import { LocalizePipe } from '../../../shared/pipes/localize.pipe';
import { Icon, IconName } from '../../../shared/ui/icon/icon';

interface Value { key: string; icon: IconName }

/** /:lang/about — what Dar is, what makes it different for Syria, live numbers, and the two main actions. */
@Component({
  selector: 're-about',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon],
  templateUrl: './about.html',
  styleUrl: './about.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class About {
  private readonly api = inject(ApiService);
  private readonly reference = inject(ReferenceDataService);
  private readonly currency = inject(CurrencyService);

  protected readonly values: Value[] = [
    { key: 'verified', icon: 'badge-check' },
    { key: 'prices', icon: 'banknote' },
    { key: 'syria', icon: 'zap' },
    { key: 'privacy', icon: 'lock' }
  ];

  private readonly listings = toSignal(
    this.api.get<SearchCountDto>('search/listings/count', undefined, { skipLoading: true, silent: true }).pipe(
      map(c => c.total), catchError(() => of(null))),
    { initialValue: null });

  private readonly agencies = toSignal(
    this.api.getPaged<AgencyCardDto>('agencies', { pageSize: 1 }, { skipLoading: true, silent: true }).pipe(
      map(p => p.totalCount), catchError(() => of(null))),
    { initialValue: null });

  protected readonly numbers = computed(() => [
    { key: 'listings', value: this.listings() },
    { key: 'agencies', value: this.agencies() },
    { key: 'governorates', value: this.reference.governorates().length || null }
  ].map(n => ({ key: n.key, text: n.value === null ? '—' : this.currency.number(n.value) })));

  constructor() {
    const t = inject(TranslocoService);
    inject(SeoService).set({ title: t.translate('pages.about.title'), description: t.translate('pages.about.lead'), path: '/about' });
  }
}
