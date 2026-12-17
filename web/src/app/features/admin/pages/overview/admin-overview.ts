import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AdminStatsDto, ListingStatus } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { BarItem, BarList } from '../../components/charts/bar-list/bar-list';
import { LineChart, LineSeries } from '../../components/charts/line-chart/line-chart';
import { StatTile } from '../../components/stat-tile/stat-tile';

const PERIODS = [7, 30, 90] as const;
const STATUS_ORDER: ListingStatus[] = ['Published', 'PendingReview', 'Draft', 'Rejected', 'Expired', 'Sold', 'Rented'];

/** /admin — work waiting, activity over the period (chart), listings by status, top areas and types. */
@Component({
  selector: 're-admin-overview',
  imports: [TranslocoPipe, StatTile, LineChart, BarList],
  templateUrl: './admin-overview.html',
  styleUrl: './admin-overview.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminOverview {
  private readonly api = inject(ApiService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly currency = inject(CurrencyService);

  protected readonly periods = PERIODS;
  protected readonly days = signal<number>(30);

  /** undefined = loading, null = failed */
  protected readonly stats = toSignal(
    toObservable(this.days).pipe(switchMap(days =>
      this.api.get<AdminStatsDto>('admin/stats/overview', { days }, { silent: true }).pipe(
        catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as AdminStatsDto | null | undefined });

  protected readonly n = (v: number) => this.currency.number(v);

  protected readonly dateLabels = computed(() => {
    const fmt = new Intl.DateTimeFormat(this.language.locale(), { day: 'numeric', month: 'short', timeZone: 'UTC' });
    return (this.stats()?.daily ?? []).map(d => fmt.format(new Date(`${d.date}T00:00:00Z`)));
  });

  protected readonly series = computed<LineSeries[]>(() => {
    this.language.lang();
    const daily = this.stats()?.daily ?? [];
    return [
      { key: 'listings', label: this.transloco.translate('admin.overview.newListings'), color: 'var(--chart-1)', values: daily.map(d => d.listings) },
      { key: 'users', label: this.transloco.translate('admin.overview.newUsers'), color: 'var(--chart-2)', values: daily.map(d => d.users) }
    ];
  });

  protected readonly byStatus = computed<BarItem[]>(() => {
    this.language.lang();
    const s = this.stats()?.listingsByStatus as Record<string, number> | undefined;
    if (!s) return [];
    return STATUS_ORDER.map(status => ({ key: status, label: this.transloco.translate(`enums.ListingStatus.${status}`), value: s[status] ?? 0 }));
  });

  protected readonly governorates = computed<BarItem[]>(() =>
    (this.stats()?.topGovernorates ?? []).map(g => ({ key: g.name, label: g.name, value: g.count })));

  protected readonly types = computed<BarItem[]>(() =>
    (this.stats()?.topPropertyTypes ?? []).map(t => ({ key: t.name, label: t.name, value: t.count })));

  protected readonly published = computed(() => (this.stats()?.listingsByStatus as Record<string, number> | undefined)?.['Published'] ?? 0);

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.overview.title'), noIndex: true });
  }
}
