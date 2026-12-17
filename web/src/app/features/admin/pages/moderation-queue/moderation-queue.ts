import { NgOptimizedImage } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { FraudRiskLevel, ModerationItemDto, PagedResult } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';
import { VerifiedBadge } from '../../../../shared/ui/verified-badge/verified-badge';

interface QueueQuery { page: number; minRisk: FraudRiskLevel | null; newestFirst: boolean }
const RISK_TONE: Record<FraudRiskLevel, string> = { Low: '', Medium: 'warn', High: 'bad', Critical: 'bad' };

/** /admin/moderation — listings waiting for review (oldest first by default: first come, first served). */
@Component({
  selector: 're-moderation-queue',
  imports: [NgOptimizedImage, RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon, VerifiedBadge],
  templateUrl: './moderation-queue.html',
  styleUrl: './moderation-queue.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ModerationQueue {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly currency = inject(CurrencyService);

  protected readonly risks: (FraudRiskLevel | null)[] = [null, 'Medium', 'High', 'Critical'];
  protected readonly query = signal<QueueQuery>({ page: 1, minRisk: null, newestFirst: false });

  protected readonly result = toSignal(
    toObservable(this.query).pipe(switchMap(q =>
      this.api.getPaged<ModerationItemDto>('admin/listings/pending', {
        page: q.page, pageSize: 20, minRisk: q.minRisk, newestFirst: q.newestFirst
      }, { silent: true }).pipe(catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as PagedResult<ModerationItemDto> | null | undefined });

  protected readonly rows = computed(() => this.result()?.items ?? []);

  constructor() {
    inject(SeoService).set({ title: inject(TranslocoService).translate('admin.moderation.title'), noIndex: true });
  }

  protected setRisk(minRisk: FraudRiskLevel | null): void {
    this.query.update(q => ({ ...q, minRisk, page: 1 }));
  }

  protected toggleOrder(): void {
    this.query.update(q => ({ ...q, newestFirst: !q.newestFirst, page: 1 }));
  }

  protected goPage(page: number): void {
    this.query.update(q => ({ ...q, page }));
  }

  protected open(item: ModerationItemDto): void {
    void this.router.navigate(this.language.link(['admin', 'moderation', item.id]));
  }

  protected price(item: ModerationItemDto): string {
    return this.currency.money(item.price, item.currency === 'SYP' ? 'SYP' : 'USD');
  }

  protected riskTone(level: FraudRiskLevel): string {
    return RISK_TONE[level];
  }
}
