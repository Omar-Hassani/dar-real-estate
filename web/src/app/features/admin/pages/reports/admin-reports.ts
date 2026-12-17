import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DialogModule } from 'primeng/dialog';
import { SelectModule } from 'primeng/select';
import { TextareaModule } from 'primeng/textarea';
import { catchError, finalize, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AdminReportDto, HandleReportRequest, PagedResult, REPORT_ACTIONS, REPORT_STATUSES, ReportAction, ReportStatus } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

interface ReportsQuery { status: ReportStatus; page: number; reload: number }

/** /admin/reports — reports by status; handle = decision + action taken + internal note. */
@Component({
  selector: 're-admin-reports',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, ButtonModule, DialogModule, SelectModule, TextareaModule, Icon],
  templateUrl: './admin-reports.html',
  styleUrl: './admin-reports.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminReports {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly auth = inject(AuthService);

  protected readonly statuses = REPORT_STATUSES;
  protected readonly query = signal<ReportsQuery>({ status: 'Open', page: 1, reload: 0 });
  protected readonly handling = signal<AdminReportDto | null>(null);
  protected readonly saving = signal(false);

  protected readonly result = toSignal(
    toObservable(this.query).pipe(switchMap(q =>
      this.api.getPaged<AdminReportDto>('admin/reports', { status: q.status, page: q.page, pageSize: 20 }, { silent: true }).pipe(
        catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as PagedResult<AdminReportDto> | null | undefined });

  protected readonly form = this.fb.group({
    status: this.fb.control<ReportStatus>('Resolved', Validators.required),
    actionTaken: this.fb.control<ReportAction>('None', Validators.required),
    adminNote: ['', Validators.maxLength(1000)]
  });

  protected readonly statusOptions = computed(() => {
    this.language.lang();
    return REPORT_STATUSES.filter(s => s !== 'Open').map(s => ({ value: s, label: this.transloco.translate(`admin.reports.status.${s}`) }));
  });
  protected readonly actionOptions = computed(() => {
    this.language.lang();
    return REPORT_ACTIONS.map(a => ({ value: a, label: this.transloco.translate(`admin.reports.action.${a}`) }));
  });

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.reports.title'), noIndex: true });
  }

  protected setStatus(status: ReportStatus): void {
    this.query.update(q => ({ ...q, status, page: 1 }));
  }

  protected goPage(page: number): void {
    this.query.update(q => ({ ...q, page }));
  }

  protected openHandle(report: AdminReportDto): void {
    this.form.reset({
      status: report.status === 'Open' ? 'Resolved' : report.status,
      actionTaken: report.actionTaken ?? 'None',
      adminNote: report.adminNote ?? ''
    });
    this.handling.set(report);
  }

  protected save(): void {
    const report = this.handling();
    this.form.markAllAsTouched();
    if (!report || this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const body: HandleReportRequest = { status: v.status, actionTaken: v.actionTaken, adminNote: v.adminNote.trim() || null };
    this.saving.set(true);
    this.api.put(`admin/reports/${report.id}`, body)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe(() => {
        this.notify.success('admin.reports.saved');
        this.handling.set(null);
        this.query.update(q => ({ ...q, reload: q.reload + 1 }));
      });
  }
}
