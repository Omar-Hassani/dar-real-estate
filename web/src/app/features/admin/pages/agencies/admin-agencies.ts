import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DrawerModule } from 'primeng/drawer';
import { InputTextModule } from 'primeng/inputtext';
import { catchError, debounceTime, distinctUntilChanged, finalize, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AdminAgencyDetailsDto, AdminAgencyDto, AdminDocumentDto, PagedResult, VerificationStatus } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { SeoService } from '../../../../core/services/seo.service';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { formatPhone } from '../../../../shared/utils/phone';
import { ReasonDialog, ReasonResult } from '../../components/reason-dialog/reason-dialog';

interface AgenciesQuery { status: VerificationStatus | null; q: string; page: number; reload: number }

/** /admin/agencies — verification requests: details, documents (private files), verify / reject. */
@Component({
  selector: 're-admin-agencies',
  imports: [ReactiveFormsModule, TranslocoPipe, RelativeTimePipe, DrawerModule, InputTextModule, Icon, ReasonDialog],
  templateUrl: './admin-agencies.html',
  styleUrl: './admin-agencies.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminAgencies {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly platform = inject(PlatformService);
  private readonly transloco = inject(TranslocoService);
  protected readonly language = inject(LanguageService);

  protected readonly statuses: (VerificationStatus | null)[] = ['Pending', 'Unverified', 'Verified', 'Rejected', null];
  protected readonly query = signal<AgenciesQuery>({ status: 'Pending', q: '', page: 1, reload: 0 });
  protected readonly search = new FormControl('', { nonNullable: true });

  protected readonly selected = signal<AdminAgencyDetailsDto | null>(null);
  protected readonly drawerOpen = signal(false);
  protected readonly busy = signal(false);
  protected readonly rejectOpen = signal(false);
  protected readonly downloading = signal<string | null>(null);

  protected readonly result = toSignal(
    toObservable(this.query).pipe(switchMap(q =>
      this.api.getPaged<AdminAgencyDto>('admin/agencies', { verificationStatus: q.status, q: q.q || null, page: q.page, pageSize: 20 }, { silent: true }).pipe(
        catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as PagedResult<AdminAgencyDto> | null | undefined });

  protected readonly phone = formatPhone;

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.agencies.title'), noIndex: true });
    this.search.valueChanges.pipe(debounceTime(400), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe(q => this.query.update(s => ({ ...s, q: q.trim(), page: 1 })));
  }

  protected setStatus(status: VerificationStatus | null): void {
    this.query.update(q => ({ ...q, status, page: 1 }));
  }

  protected goPage(page: number): void {
    this.query.update(q => ({ ...q, page }));
  }

  protected open(agency: AdminAgencyDto): void {
    this.selected.set(null);
    this.drawerOpen.set(true);
    this.api.get<AdminAgencyDetailsDto>(`admin/agencies/${agency.id}`).subscribe({
      next: d => this.selected.set(d),
      error: () => this.drawerOpen.set(false)
    });
  }

  /** Private file: fetched with the admin's token, shown in a new tab as a blob URL. */
  protected viewDocument(doc: AdminDocumentDto): void {
    const win = this.platform.window;
    if (!win) return;
    const tab = win.open('', '_blank');
    this.downloading.set(doc.id);
    this.api.download(doc.downloadUrl, { skipLoading: true })
      .pipe(finalize(() => this.downloading.set(null)))
      .subscribe({
        next: blob => {
          const url = URL.createObjectURL(blob);
          if (tab) tab.location.href = url; else win.open(url, '_blank');
          setTimeout(() => URL.revokeObjectURL(url), 60_000);
        },
        error: () => tab?.close()
      });
  }

  protected async verify(): Promise<void> {
    const agency = this.selected()?.agency;
    if (!agency || this.busy()) return;
    const ok = await this.confirm.ask({ title: 'admin.agencies.verifyTitle', message: 'admin.agencies.verifyText', acceptLabel: 'admin.agencies.verify', params: { name: agency.nameAr } });
    if (!ok) return;
    this.busy.set(true);
    this.api.post(`admin/agencies/${agency.id}/verify`, { note: null })
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe(() => this.done('admin.agencies.verified'));
  }

  protected reject(result: ReasonResult): void {
    const agency = this.selected()?.agency;
    if (!agency) return;
    this.busy.set(true);
    this.api.post(`admin/agencies/${agency.id}/reject`, { reason: result.reason })
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe(() => { this.rejectOpen.set(false); this.done('admin.agencies.rejected'); });
  }

  protected tone(status: VerificationStatus): string {
    return status === 'Verified' ? 'good' : status === 'Pending' ? 'warn' : status === 'Rejected' ? 'bad' : '';
  }

  private done(message: string): void {
    this.notify.success(message);
    this.drawerOpen.set(false);
    this.query.update(q => ({ ...q, reload: q.reload + 1 }));
  }
}
