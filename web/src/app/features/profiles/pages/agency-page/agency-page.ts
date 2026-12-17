import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { combineLatest, distinctUntilChanged, map, switchMap } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { ApiService } from '../../../../core/api/api.service';
import { Loadable, loadable, LOADING } from '../../../../core/api/loadable';
import { AgencyPublicDto } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { MapMarker } from '../../../../core/maps/map-provider';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { MapView } from '../../../../shared/components/map-view/map-view';
import { ShareMenu } from '../../../../shared/components/share-menu/share-menu';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { NotFound } from '../../../pages/not-found/not-found';
import { ProfileHeader, ProfileStat } from '../../components/profile-header/profile-header';
import { ProfileListings } from '../../components/profile-listings/profile-listings';

/** Public agency page — /:lang/agencies/{slug}: about, office location and the agency's listings. */
@Component({
  selector: 're-agency-page',
  imports: [TranslocoPipe, Icon, EmptyState, NotFound, MapView, ShareMenu, ProfileHeader, ProfileListings],
  templateUrl: './agency-page.html',
  styleUrl: './agency-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgencyPage {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly currency = inject(CurrencyService);
  private readonly seo = inject(SeoService);

  private readonly reload = signal(0);

  private readonly slug$ = this.route.paramMap.pipe(map(p => p.get('slug') ?? ''), distinctUntilChanged());

  protected readonly state = toSignal(
    combineLatest([this.slug$, toObservable(this.language.lang), toObservable(this.reload)]).pipe(
      switchMap(([slug]) => loadable(this.api.get<AgencyPublicDto>(`agencies/${encodeURIComponent(slug)}`, undefined, { silent: true })))),
    { initialValue: LOADING as Loadable<AgencyPublicDto> });

  protected readonly agency = computed(() => this.state().data);
  protected readonly path = computed(() => `/agencies/${this.agency()?.slug ?? ''}`);
  protected readonly listingsEndpoint = computed(() => `agencies/${this.agency()?.slug}/listings`);

  protected readonly place = computed(() => {
    const a = this.agency();
    if (!a) return '';
    const sep = this.language.lang() === 'ar' ? '، ' : ', ';
    return [a.city, a.city === a.governorate ? null : a.governorate].filter(Boolean).join(sep);
  });

  protected readonly markers = computed<MapMarker[]>(() => {
    const a = this.agency();
    return a?.location ? [{ id: a.id, position: a.location }] : [];
  });

  protected readonly directionsUrl = computed(() => {
    const p = this.agency()?.location;
    return p ? `https://www.google.com/maps/dir/?api=1&destination=${p.lat},${p.lng}` : null;
  });

  protected readonly stats = computed<ProfileStat[]>(() => {
    this.language.lang();
    const a = this.agency();
    if (!a) return [];
    return [
      { label: this.transloco.translate('profiles.stats.activeListings'), value: this.currency.number(a.activeListingsCount) },
      { label: this.transloco.translate('profiles.stats.memberSince'), value: String(new Date(a.memberSince).getFullYear()) }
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

  private applySeo(a: AgencyPublicDto): void {
    const url = `${environment.siteUrl}/${this.language.lang()}${this.path()}`;
    const abs = (u: string | null | undefined) => (u ? (/^https?:/.test(u) ? u : `${environment.siteUrl}${u}`) : undefined);

    const about = (a.description ?? '').replace(/\s+/g, ' ').trim();
    const fallback: string = this.transloco.translate('profiles.agency.seoDescription', {
      name: a.name, place: this.place(), count: this.currency.number(a.activeListingsCount)
    });

    this.seo.set({
      title: this.transloco.translate('profiles.agency.seoTitle', { name: a.name, place: this.place() }),
      description: (about || fallback).slice(0, 300),
      image: a.logoUrl,
      path: this.path(),
      noIndex: !a.isVerified,
      jsonLd: {
        '@context': 'https://schema.org',
        '@type': 'RealEstateAgent',
        '@id': `${url}#agency`,
        name: a.name,
        url,
        logo: abs(a.logoUrl),
        image: abs(a.logoUrl),
        description: a.description ?? undefined,
        address: {
          '@type': 'PostalAddress',
          streetAddress: a.addressDetails ?? undefined,
          addressLocality: a.city ?? undefined,
          addressRegion: a.governorate,
          addressCountry: 'SY'
        },
        geo: a.location ? { '@type': 'GeoCoordinates', latitude: a.location.lat, longitude: a.location.lng } : undefined,
        aggregateRating: a.ratingCount > 0
          ? { '@type': 'AggregateRating', ratingValue: a.ratingAverage, ratingCount: a.ratingCount, bestRating: 5, worstRating: 1 }
          : undefined
      }
    });
  }
}
