import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { InputTextModule } from 'primeng/inputtext';
import { SelectModule } from 'primeng/select';
import { catchError, combineLatest, debounceTime, distinctUntilChanged, finalize, map, merge, of, switchMap, tap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AgencyCardDto, PagedResult } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { SeoService } from '../../../../core/services/seo.service';
import { AgencyCard } from '../../../../shared/components/agency-card/agency-card';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';

const PAGE_SIZE = 18;

interface DirectoryQuery { q: string; governorateId: number | null }

/** Verified agencies — /:lang/agencies?q=&governorateId=. Filters live in the URL (shareable, server-rendered). */
@Component({
  selector: 're-agencies-directory',
  imports: [ReactiveFormsModule, TranslocoPipe, InputTextModule, SelectModule, AgencyCard, EmptyState, Icon],
  templateUrl: './agencies-directory.html',
  styleUrl: './agencies-directory.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgenciesDirectory {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly seo = inject(SeoService);
  protected readonly reference = inject(ReferenceDataService);
  protected readonly currency = inject(CurrencyService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly form = this.fb.group({
    q: [''],
    governorateId: this.fb.control<number | null>(null)
  });

  protected readonly items = signal<AgencyCardDto[] | null>(null);
  protected readonly total = signal(0);
  protected readonly page = signal(1);
  protected readonly hasNext = signal(false);
  protected readonly loadingMore = signal(false);
  protected readonly failed = signal(false);
  protected readonly query = signal<DirectoryQuery>({ q: '', governorateId: null });
  protected readonly placeholders = [1, 2, 3, 4, 5, 6];

  protected readonly hasFilters = computed(() => !!this.query().q || this.query().governorateId !== null);
  protected readonly governorateName = computed(() =>
    this.reference.governorates().find(g => g.id === this.query().governorateId)?.name ?? null);

  constructor() {
    const query$ = this.route.queryParamMap.pipe(
      map(p => ({ q: (p.get('q') ?? '').trim(), governorateId: Number(p.get('governorateId')) || null })),
      distinctUntilChanged((a, b) => a.q === b.q && a.governorateId === b.governorateId));

    // URL → form + results (first page). Also re-runs on language change (names are localized).
    combineLatest([query$, toObservable(this.language.lang)]).pipe(
      tap(([q]) => {
        this.query.set(q);
        this.form.setValue({ q: q.q, governorateId: q.governorateId }, { emitEvent: false });
        this.items.set(null);
        this.failed.set(false);
      }),
      switchMap(([q]) => this.fetch(q, 1)),
      takeUntilDestroyed()
    ).subscribe(result => {
      if (!result) { this.items.set([]); this.failed.set(true); return; }
      this.apply(result, false);
    });

    // Form → URL: typing is debounced, the governorate applies at once.
    merge(
      this.form.controls.q.valueChanges.pipe(debounceTime(400)),
      this.form.controls.governorateId.valueChanges
    ).pipe(takeUntilDestroyed()).subscribe(() => this.navigate());

    effect(() => {
      const total = this.total();
      const items = this.items();
      this.language.lang();
      if (items === null) return;
      untracked(() => this.applySeo(total));
    });
  }

  protected loadMore(): void {
    if (this.loadingMore() || !this.hasNext()) return;
    this.loadingMore.set(true);
    this.fetch(this.query(), this.page() + 1)
      .pipe(finalize(() => this.loadingMore.set(false)))
      .subscribe(result => result && this.apply(result, true));
  }

  protected clear(): void {
    this.form.setValue({ q: '', governorateId: null }, { emitEvent: false });
    this.navigate();
  }

  private navigate(): void {
    const { q, governorateId } = this.form.getRawValue();
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { q: q.trim() || null, governorateId: governorateId ?? null },
      replaceUrl: true
    });
  }

  private fetch(q: DirectoryQuery, page: number) {
    return this.api.getPaged<AgencyCardDto>('agencies', {
      q: q.q || null, governorateId: q.governorateId, page, pageSize: PAGE_SIZE
    }, { skipLoading: page > 1, silent: true }).pipe(
      map(r => r as PagedResult<AgencyCardDto> | null),
      catchError(() => of(null)));
  }

  private apply(result: PagedResult<AgencyCardDto>, append: boolean): void {
    this.items.update(current => (append && current ? [...current, ...result.items] : result.items));
    this.total.set(result.totalCount);
    this.page.set(result.page);
    this.hasNext.set(result.hasNext);
  }

  private applySeo(total: number): void {
    const place = this.governorateName();
    const title = place
      ? this.transloco.translate('profiles.directory.titleIn', { place })
      : this.transloco.translate('profiles.directory.title');
    const q = this.query();
    this.seo.set({
      title,
      description: this.transloco.translate('profiles.directory.seoDescription', { count: this.currency.number(total), place: place ?? this.transloco.translate('profiles.directory.syria') }),
      path: q.governorateId && !q.q ? `/agencies?governorateId=${q.governorateId}` : '/agencies',
      // Free-text searches are not pages worth indexing.
      noIndex: !!q.q || total === 0
    });
  }
}
