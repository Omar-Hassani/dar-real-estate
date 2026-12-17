import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DatePickerModule } from 'primeng/datepicker';
import { InputNumberModule } from 'primeng/inputnumber';
import { InputTextModule } from 'primeng/inputtext';
import { catchError, finalize, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AdminRateDto, SetManualRateRequest } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { LineChart, LineSeries } from '../../components/charts/line-chart/line-chart';

const sellNotBelowBuy = (group: AbstractControl): ValidationErrors | null => {
  const buy = group.get('buyRate')?.value as number | null;
  const sell = group.get('sellRate')?.value as number | null;
  return buy !== null && sell !== null && sell < buy ? { sellBelowBuy: true } : null;
};

/**
 * /admin/exchange-rates — the parallel-market USD→SYP rate that converts every price on the site.
 * Normally synced from the providers; a manual rate (optionally locked for a while) overrides it.
 */
@Component({
  selector: 're-admin-rates',
  imports: [ReactiveFormsModule, TranslocoPipe, RelativeTimePipe, ButtonModule, DatePickerModule, InputNumberModule, InputTextModule, FieldError, Icon, LineChart],
  templateUrl: './admin-rates.html',
  styleUrl: './admin-rates.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminRates {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  protected readonly currency = inject(CurrencyService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly periods = [7, 30, 90];
  protected readonly days = signal(30);
  private readonly reload = signal(0);
  protected readonly saving = signal(false);
  protected readonly syncing = signal(false);
  protected readonly minLock = new Date(Date.now() + 3600_000);

  protected readonly history = toSignal(
    toObservable(computed(() => ({ days: this.days(), reload: this.reload() }))).pipe(switchMap(({ days }) =>
      this.api.get<AdminRateDto[]>('admin/exchange-rates', { type: 'ParallelMarket', days }, { silent: true }).pipe(
        catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as AdminRateDto[] | null | undefined });

  /** Newest first for the table; oldest first for the chart. */
  protected readonly rows = computed(() => [...(this.history() ?? [])].sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom)));
  protected readonly latest = computed(() => this.rows()[0] ?? null);
  protected readonly locked = computed(() => {
    const until = this.latest()?.lockedUntil;
    return until && new Date(until).getTime() > Date.now() ? until : null;
  });

  private readonly chronological = computed(() => [...this.rows()].reverse());
  protected readonly labels = computed(() => {
    const fmt = new Intl.DateTimeFormat(this.language.locale(), { day: 'numeric', month: 'short' });
    return this.chronological().map(r => fmt.format(new Date(r.effectiveFrom)));
  });
  protected readonly series = computed<LineSeries[]>(() => {
    this.language.lang();
    return [{ key: 'mid', label: this.transloco.translate('admin.rates.mid'), color: 'var(--chart-1)', values: this.chronological().map(r => r.mid) }];
  });

  protected readonly form = this.fb.group({
    buyRate: this.fb.control<number | null>(null, [Validators.required, Validators.min(1), Validators.max(1_000_000)]),
    sellRate: this.fb.control<number | null>(null, [Validators.required, Validators.min(1), Validators.max(1_000_000)]),
    lockedUntil: this.fb.control<Date | null>(null),
    note: ['', Validators.maxLength(500)]
  }, { validators: sellNotBelowBuy });

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.rates.title'), noIndex: true });
  }

  protected rate(value: number): string {
    return this.currency.number(value, 2);
  }

  protected async save(): Promise<void> {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const ok = await this.confirm.ask({
      title: 'admin.rates.confirmTitle', message: 'admin.rates.confirmText', acceptLabel: 'admin.rates.apply',
      params: { mid: this.rate((v.buyRate! + v.sellRate!) / 2) }
    });
    if (!ok) return;
    const body: SetManualRateRequest = {
      buyRate: v.buyRate!, sellRate: v.sellRate!,
      lockedUntil: v.lockedUntil ? v.lockedUntil.toISOString() : null,
      note: v.note.trim() || null
    };
    this.saving.set(true);
    this.api.post<AdminRateDto>('admin/exchange-rates', body)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe(() => {
        this.notify.success('admin.rates.saved');
        this.form.reset({ buyRate: null, sellRate: null, lockedUntil: null, note: '' });
        this.reload.update(n => n + 1);
      });
  }

  protected unlock(): void {
    this.saving.set(true);
    this.api.delete('admin/exchange-rates/lock')
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe(() => { this.notify.success('admin.rates.unlocked'); this.reload.update(n => n + 1); });
  }

  protected sync(): void {
    this.syncing.set(true);
    this.api.post('admin/exchange-rates/sync')
      .pipe(finalize(() => this.syncing.set(false)))
      .subscribe(() => { this.notify.success('admin.rates.synced'); this.reload.update(n => n + 1); });
  }
}
