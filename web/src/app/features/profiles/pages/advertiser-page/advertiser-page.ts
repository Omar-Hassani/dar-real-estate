import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { combineLatest, distinctUntilChanged, map, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { Loadable, loadable, LOADING } from '../../../../core/api/loadable';
import { PublicProfileDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { ReportDialog, ReportTarget } from '../../../../shared/components/report-dialog/report-dialog';
import { ShareMenu } from '../../../../shared/components/share-menu/share-menu';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { NotFound } from '../../../pages/not-found/not-found';
import { ProfileHeader, ProfileStat } from '../../components/profile-header/profile-header';
import { ProfileListings } from '../../components/profile-listings/profile-listings';

/** Public profile of an advertiser — /:lang/users/{id}. No phone number here: contact is per listing. */
@Component({
  selector: 're-advertiser-page',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon, EmptyState, NotFound, ShareMenu, ReportDialog, ProfileHeader, ProfileListings],
  templateUrl: './advertiser-page.html',
  styleUrl: './advertiser-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdvertiserPage {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly currency = inject(CurrencyService);
  private readonly seo = inject(SeoService);
  private readonly auth = inject(AuthService);

  private readonly reload = signal(0);
  protected readonly reportOpen = signal(false);

  private readonly id$ = this.route.paramMap.pipe(map(p => p.get('id') ?? ''), distinctUntilChanged());

  protected readonly state = toSignal(
    combineLatest([this.id$, toObservable(this.language.lang), toObservable(this.reload)]).pipe(
      switchMap(([id]) => loadable(this.api.get<PublicProfileDto>(`users/${encodeURIComponent(id)}`, undefined, { silent: true })))),
    { initialValue: LOADING as Loadable<PublicProfileDto> });

  protected readonly profile = computed(() => this.state().data);
  protected readonly path = computed(() => `/users/${this.profile()?.id ?? ''}`);
  protected readonly listingsEndpoint = computed(() => `users/${this.profile()?.id}/listings`);
  protected readonly reportTarget = computed<ReportTarget>(() => ({ kind: 'user', id: this.profile()?.id ?? '' }));

  protected readonly subtitle = computed(() => {
    const p = this.profile();
    if (!p) return null;
    const type = this.transloco.translate(`enums.AccountType.${p.accountType}`);
    return p.agency ? this.transloco.translate('profiles.advertiser.memberOf', { type, agency: p.agency.name }) : type;
  });

  protected readonly stats = computed<ProfileStat[]>(() => {
    this.language.lang();
    const p = this.profile();
    if (!p) return [];
    return [
      { label: this.transloco.translate('profiles.stats.activeListings'), value: this.currency.number(p.activeListingsCount) },
      { label: this.transloco.translate('profiles.stats.memberSince'), value: String(new Date(p.memberSince).getFullYear()) }
    ];
  });

  constructor() {
    effect(() => {
      const state = this.state();
      this.language.lang();
      if (state.status !== 'success') return;
      untracked(() => this.applySeo(state.data));
    });
  }

  protected retry(): void {
    this.reload.update(n => n + 1);
  }

  protected openReport(): void {
    if (this.auth.requireLogin()) this.reportOpen.set(true);
  }

  private applySeo(p: PublicProfileDto): void {
    this.seo.set({
      title: this.transloco.translate('profiles.advertiser.seoTitle', { name: p.fullName }),
      description: this.transloco.translate('profiles.advertiser.seoDescription', {
        name: p.fullName, count: this.currency.number(p.activeListingsCount)
      }),
      image: p.avatarUrl,
      type: 'website',
      path: this.path(),
      // Profiles with nothing to show are thin pages: keep them out of the index.
      noIndex: p.activeListingsCount === 0,
      jsonLd: {
        '@context': 'https://schema.org',
        '@type': 'Person',
        name: p.fullName,
        image: p.avatarUrl ?? undefined,
        memberOf: p.agency ? { '@type': 'RealEstateAgent', name: p.agency.name } : undefined
      }
    });
  }
}
