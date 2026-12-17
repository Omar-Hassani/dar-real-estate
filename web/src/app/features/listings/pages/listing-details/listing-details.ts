import { Location } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, combineLatest, distinctUntilChanged, map, of, startWith, switchMap } from 'rxjs';
import { environment } from '../../../../../environments/environment';
import { ApiService } from '../../../../core/api/api.service';
import { Loadable, loadable, LOADING } from '../../../../core/api/loadable';
import { ListingCardDto, ListingDetailsDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { FavoritesService } from '../../../../core/services/favorites.service';
import { PlatformService } from '../../../../core/services/platform.service';
import { SeoService } from '../../../../core/services/seo.service';
import { NotFound } from '../../../pages/not-found/not-found';
import { ImageGallery } from '../../../../shared/components/image-gallery/image-gallery';
import { ReportDialog, ReportTarget } from '../../../../shared/components/report-dialog/report-dialog';
import { ShareMenu } from '../../../../shared/components/share-menu/share-menu';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ContactBar } from '../../components/contact-bar/contact-bar';
import { ContactPanel } from '../../components/contact-panel/contact-panel';
import { ListingAmenities } from '../../components/listing-amenities/listing-amenities';
import { ListingDescription } from '../../components/listing-description/listing-description';
import { ListingFacts } from '../../components/listing-facts/listing-facts';
import { ListingLocation } from '../../components/listing-location/listing-location';
import { SimilarListings } from '../../components/similar-listings/similar-listings';
import { ListingContactService } from '../../data-access/listing-contact.service';

interface Crumb { label: string; link: unknown[] | null; query?: Record<string, unknown> }

/**
 * Listing details — /:lang/listings/{referenceNumber}-{slug}.
 * Server-rendered (the full listing, JSON-LD and Open Graph tags are in the HTML for Google and for
 * WhatsApp / Facebook link previews). Only the reference number in the URL matters; a stale or
 * translated slug is replaced by the canonical one.
 */
@Component({
  selector: 're-listing-details',
  imports: [
    RouterLink, TranslocoPipe, LocalizePipe, RelativeTimePipe, Icon, EmptyState, NotFound, ImageGallery, ShareMenu, ReportDialog,
    ListingFacts, ListingAmenities, ListingDescription, ListingLocation, ContactPanel, ContactBar, SimilarListings
  ],
  templateUrl: './listing-details.html',
  styleUrl: './listing-details.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [ListingContactService]
})
export class ListingDetails {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly currency = inject(CurrencyService);
  private readonly seo = inject(SeoService);
  private readonly platform = inject(PlatformService);
  private readonly auth = inject(AuthService);
  private readonly contact = inject(ListingContactService);
  protected readonly favorites = inject(FavoritesService);

  private readonly reload = signal(0);
  protected readonly reportOpen = signal(false);

  private readonly slug$ = this.route.paramMap.pipe(map(p => p.get('slug') ?? ''), distinctUntilChanged());

  /** Re-fetched when the slug or the language changes (texts and names come localized from the API). */
  protected readonly state = toSignal(
    combineLatest([this.slug$, toObservable(this.language.lang), toObservable(this.reload)]).pipe(
      switchMap(([slug]) => loadable(
        this.api.get<ListingDetailsDto>(`listings/slug/${encodeURIComponent(slug)}`, undefined, { silent: true })))),
    { initialValue: LOADING as Loadable<ListingDetailsDto> });

  protected readonly listing = computed(() => this.state().data);

  protected readonly similar = toSignal(
    toObservable(computed(() => this.listing()?.id ?? null)).pipe(
      distinctUntilChanged(),
      switchMap(id => (id
        ? this.api.get<ListingCardDto[]>(`listings/${id}/similar`, { take: 8 }, { skipLoading: true, silent: true }).pipe(
            catchError(() => of([] as ListingCardDto[])), startWith(null))
        : of(null)))),
    { initialValue: null });

  protected readonly path = computed(() => {
    const l = this.listing();
    return l ? `/listings/${l.referenceNumber}-${l.slug}` : '';
  });

  protected readonly title = computed(() => {
    const l = this.listing();
    if (!l) return '';
    return l.title || this.transloco.translate(`listing.fallbackTitle.${l.offerType}`, { type: l.propertyType.name });
  });

  protected readonly place = computed(() => {
    const l = this.listing();
    if (!l) return '';
    const sep = this.language.lang() === 'ar' ? '، ' : ', ';
    return [l.neighborhood?.name, l.city.name, l.city.name === l.governorate.name ? null : l.governorate.name].filter(Boolean).join(sep);
  });

  protected readonly crumbs = computed<Crumb[]>(() => {
    const l = this.listing();
    if (!l) return [];
    return [
      { label: this.transloco.translate('nav.home'), link: [''] },
      { label: this.transloco.translate(`enums.OfferType.${l.offerType}`), link: ['search'], query: { offerType: l.offerType } },
      { label: l.governorate.name, link: ['search'], query: { offerType: l.offerType, governorateId: l.governorate.id } },
      ...(l.city.name !== l.governorate.name
        ? [{ label: l.city.name, link: ['search'], query: { offerType: l.offerType, governorateId: l.governorate.id, cityId: l.city.id } }]
        : []),
      { label: `#${l.referenceNumber}`, link: null }
    ];
  });

  protected readonly isFavorite = computed(() => {
    const l = this.listing();
    return l ? this.favorites.isFavorite(l.id) : false;
  });

  protected readonly reportTarget = computed<ReportTarget>(() => ({ kind: 'listing', id: this.listing()?.id ?? '' }));
  protected readonly isPublished = computed(() => this.listing()?.status === 'Published');

  constructor() {
    effect(() => {
      const state = this.state();
      this.language.lang();
      untracked(() => {
        if (state.status !== 'success') return;
        this.contact.setListing(state.data.id);
        this.applySeo(state.data);
        this.fixUrl(state.data);
      });
    });
  }

  protected retry(): void {
    this.reload.update(n => n + 1);
  }

  protected toggleFavorite(): void {
    const l = this.listing();
    if (l) this.favorites.toggle(l.id);
  }

  protected openReport(): void {
    if (this.auth.requireLogin()) this.reportOpen.set(true);
  }

  /** Old / other-language slug in the address bar → canonical one, without a navigation. */
  private fixUrl(listing: ListingDetailsDto): void {
    if (!this.platform.isBrowser) return;
    const canonical = `/${this.language.lang()}/listings/${listing.referenceNumber}-${listing.slug}`;
    const [current, query] = this.location.path().split('?');
    if (decodeURIComponent(current) !== canonical) this.location.replaceState(canonical, query ?? '');
  }

  private applySeo(l: ListingDetailsDto): void {
    const title = this.title();
    const price = this.currency.format(l.price);
    const facts = [
      price?.primary,
      `${this.currency.number(l.area)} ${this.transloco.translate('common.sqm')}`,
      l.bedrooms ? this.transloco.translate('components.propertyCard.bedrooms', { count: l.bedrooms }) : null,
      this.place()
    ].filter(Boolean).join(' · ');
    const description = `${facts}. ${(l.description ?? '').replace(/\s+/g, ' ').trim()}`.slice(0, 300);
    const image = l.media[0]?.mediumUrl ?? l.media[0]?.url ?? null;

    this.seo.set({
      title: `${title} — ${this.place()}`,
      description,
      image,
      type: 'article',
      path: this.path(),
      noIndex: l.status !== 'Published',
      jsonLd: this.jsonLd(l, title, description)
    });
  }

  private jsonLd(l: ListingDetailsDto, title: string, description: string): Record<string, unknown> {
    const site = environment.siteUrl;
    const lang = this.language.lang();
    const url = `${site}/${lang}${this.path()}`;
    const abs = (u: string) => (/^https?:/.test(u) ? u : `${site}${u}`);
    const residential = ['apartment', 'arabic-house', 'villa', 'chalet', 'building'];
    const icon = l.propertyType.icon ?? '';

    const listing: Record<string, unknown> = {
      '@type': 'RealEstateListing',
      '@id': `${url}#listing`,
      name: title,
      description,
      url,
      inLanguage: lang,
      datePosted: l.publishedAt ?? undefined,
      image: l.media.map(m => abs(m.url)),
      offers: {
        '@type': 'Offer',
        price: l.price.amount,
        priceCurrency: l.price.currency,
        businessFunction: l.offerType === 'Sale' ? 'http://purl.org/goodrelations/v1#Sell' : 'http://purl.org/goodrelations/v1#LeaseOut',
        availability: l.status === 'Published' ? 'https://schema.org/InStock' : 'https://schema.org/SoldOut'
      },
      about: {
        '@type': residential.some(r => icon.includes(r)) || icon === 'home' ? 'Accommodation' : 'Place',
        floorSize: { '@type': 'QuantitativeValue', value: l.area, unitCode: 'MTK' },
        numberOfRooms: l.bedrooms ?? undefined,
        numberOfBathroomsTotal: l.bathrooms ?? undefined,
        address: {
          '@type': 'PostalAddress',
          addressLocality: l.city.name,
          addressRegion: l.governorate.name,
          streetAddress: l.neighborhood?.name,
          addressCountry: 'SY'
        },
        // The exact point is published only when the advertiser allowed it.
        geo: l.location && !l.isLocationApproximate
          ? { '@type': 'GeoCoordinates', latitude: l.location.lat, longitude: l.location.lng }
          : undefined
      }
    };

    const breadcrumb = {
      '@type': 'BreadcrumbList',
      itemListElement: this.crumbs().map((c, i) => ({
        '@type': 'ListItem',
        position: i + 1,
        name: c.label,
        item: c.link
          ? `${site}/${lang}/${c.link.join('/')}${c.query ? '?' + new URLSearchParams(c.query as Record<string, string>).toString() : ''}`.replace(/\/$/, '')
          : url
      }))
    };

    return { '@context': 'https://schema.org', '@graph': [listing, breadcrumb] };
  }
}
