import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { combineLatest, finalize, map, Observable, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { Loadable, loadable, LOADING } from '../../../../core/api/loadable';
import { AdminListingDto, ModerationItemDto, PagedResult, RejectListingRequest, UnpublishListingRequest } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { ImageGallery } from '../../../../shared/components/image-gallery/image-gallery';
import { PriceDisplay } from '../../../../shared/components/price-display/price-display';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { VerifiedBadge } from '../../../../shared/ui/verified-badge/verified-badge';
import { formatPhone } from '../../../../shared/utils/phone';
import { ListingAmenities } from '../../../listings/components/listing-amenities/listing-amenities';
import { ListingFacts } from '../../../listings/components/listing-facts/listing-facts';
import { ListingLocation } from '../../../listings/components/listing-location/listing-location';
import { ReasonDialog, ReasonResult } from '../../components/reason-dialog/reason-dialog';

type Decision = 'reject' | 'unpublish';
const PRESET_KEYS = ['photos', 'incomplete', 'price', 'duplicate', 'contact', 'rules'];

/**
 * /admin/moderation/:id — everything the moderator needs on one screen (both languages, photos, facts,
 * map, owner, history, open reports) and the decision. After deciding, the next waiting listing opens.
 */
@Component({
  selector: 're-moderation-review',
  imports: [
    RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon, EmptyState, VerifiedBadge, ImageGallery, PriceDisplay,
    ListingFacts, ListingAmenities, ListingLocation, ReasonDialog
  ],
  templateUrl: './moderation-review.html',
  styleUrl: './moderation-review.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ModerationReview {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly notify = inject(NotifyService);
  private readonly transloco = inject(TranslocoService);

  private readonly reload = signal(0);
  protected readonly busy = signal(false);
  protected readonly dialog = signal<Decision | null>(null);
  protected readonly dialogOpen = computed(() => this.dialog() !== null);

  protected readonly state = toSignal(
    combineLatest([this.route.paramMap.pipe(map(p => p.get('id') ?? '')), toObservable(this.language.lang), toObservable(this.reload)]).pipe(
      switchMap(([id]) => loadable(this.api.get<AdminListingDto>(`admin/listings/${id}`, undefined, { silent: true })))),
    { initialValue: LOADING as Loadable<AdminListingDto> });

  protected readonly data = computed(() => this.state().data);
  protected readonly listing = computed(() => this.data()?.listing ?? null);
  protected readonly ownerPhone = computed(() => formatPhone(this.data()?.ownerPhone));
  protected readonly isPending = computed(() => this.listing()?.status === 'PendingReview');
  protected readonly isPublished = computed(() => this.listing()?.status === 'Published');
  protected readonly publicLink = computed(() => {
    const l = this.listing();
    return l ? ['listings', `${l.referenceNumber}-${l.slug}`] : null;
  });

  protected readonly presets = computed(() => {
    this.language.lang();
    return PRESET_KEYS.map(k => this.transloco.translate(`admin.moderation.presets.${k}`));
  });

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.moderation.reviewTitle'), noIndex: true });
  }

  protected approve(): void {
    const id = this.listing()?.id;
    if (!id || this.busy()) return;
    this.decide(this.api.post(`admin/listings/${id}/approve`, { note: null }), 'admin.moderation.approved');
  }

  protected onReason(result: ReasonResult): void {
    const id = this.listing()?.id;
    const kind = this.dialog();
    if (!id || !kind) return;
    if (kind === 'reject') {
      const body: RejectListingRequest = { reason: result.reason, internalNote: result.note };
      this.decide(this.api.post(`admin/listings/${id}/reject`, body), 'admin.moderation.rejected');
    } else {
      const body: UnpublishListingRequest = { reason: result.reason };
      this.decide(this.api.post(`admin/listings/${id}/unpublish`, body), 'admin.moderation.unpublished');
    }
  }

  protected retry(): void {
    this.reload.update(n => n + 1);
  }

  /** Runs the decision, then opens the next listing in the queue (or goes back to the queue). */
  private decide(request: Observable<unknown>, message: string): void {
    const current = this.listing()?.id;
    this.busy.set(true);
    request.pipe(
      switchMap(() => this.api.getPaged<ModerationItemDto>('admin/listings/pending', { page: 1, pageSize: 2 }, { skipLoading: true, silent: true })),
      finalize(() => this.busy.set(false))
    ).subscribe({
      next: (page: PagedResult<ModerationItemDto>) => {
        this.notify.success(message);
        this.dialog.set(null);
        const next = page.items.find(i => i.id !== current);
        void this.router.navigate(this.language.link(next ? ['admin', 'moderation', next.id] : ['admin', 'moderation']));
      },
      error: () => this.reload.update(n => n + 1)
    });
  }
}
