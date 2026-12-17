import { ChangeDetectionStrategy, Component, computed, inject, OnInit, Signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { catchError, map, Observable, of, switchMap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ApiService } from '../../core/api/api.service';
import { AgencyCardDto, ListingCardDto, PagedResult, SearchCountDto } from '../../core/api/models';
import { LanguageService } from '../../core/i18n/language.service';
import { CurrencyService } from '../../core/services/currency.service';
import { SeoService } from '../../core/services/seo.service';
import { LocalizePipe } from '../../shared/pipes/localize.pipe';
import { Icon } from '../../shared/ui/icon/icon';
import { AgenciesStrip } from './components/agencies-strip/agencies-strip';
import { GovernoratesGrid } from './components/governorates-grid/governorates-grid';
import { HeroSearch } from './components/hero-search/hero-search';
import { ListingSection } from './components/listing-section/listing-section';
import { WhyUs } from './components/why-us/why-us';

/**
 * Home page. Listings are fetched during SSR (crawlers and link previews see real content) and
 * re-fetched when the language changes (names come localized from the API).
 */
@Component({
  selector: 're-home',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, Icon, HeroSearch, ListingSection, GovernoratesGrid, WhyUs, AgenciesStrip],
  templateUrl: './home.html',
  styleUrl: './home.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Home implements OnInit {
  private readonly api = inject(ApiService);
  private readonly seo = inject(SeoService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly currency = inject(CurrencyService);

  private readonly lang$ = toObservable(this.language.lang);

  protected readonly featured = this.load(() =>
    this.api.getPaged<ListingCardDto>('search/listings', { onlyFeatured: true, pageSize: 8 }, { skipLoading: true }).pipe(map(p => p.items)));

  protected readonly latest = this.load(() =>
    this.api.getPaged<ListingCardDto>('search/listings', { sort: 'Newest', pageSize: 8 }, { skipLoading: true }).pipe(map(p => p.items)));

  protected readonly agencies = this.load(() =>
    this.api.getPaged<AgencyCardDto>('agencies', { pageSize: 4 }, { skipLoading: true }).pipe(map((p: PagedResult<AgencyCardDto>) => p.items)));

  protected readonly total = toSignal(
    this.api.get<SearchCountDto>('search/listings/count', undefined, { skipLoading: true, silent: true }).pipe(
      map(c => c.total), catchError(() => of(null))),
    { initialValue: null });

  protected readonly totalText = computed(() => (this.total() ? this.currency.number(this.total()!) : null));

  ngOnInit(): void {
    this.seo.set({
      description: this.transloco.translate('home.seo.description'),
      path: '/',
      jsonLd: {
        '@context': 'https://schema.org',
        '@type': 'WebSite',
        name: this.transloco.translate('app.name'),
        url: `${environment.siteUrl}/${this.language.lang()}`,
        potentialAction: {
          '@type': 'SearchAction',
          target: `${environment.siteUrl}/${this.language.lang()}/search?q={search_term_string}`,
          'query-input': 'required name=search_term_string'
        }
      }
    });
  }

  /** Re-runs the request on language change; errors render as an empty section instead of breaking the page. */
  private load<T>(request: () => Observable<T[]>): Signal<T[] | null> {
    const source$: Observable<T[] | null> = this.lang$.pipe(
      switchMap(() => request().pipe(catchError(() => of([] as T[]))))
    );
    return toSignal(source$, { initialValue: null });
  }
}
