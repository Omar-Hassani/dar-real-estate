import { ChangeDetectionStrategy, Component, effect, inject, model, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DrawerModule } from 'primeng/drawer';
import { catchError, debounceTime, map, of, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { SearchCountDto } from '../../../../core/api/models';
import { CurrencyService } from '../../../../core/services/currency.service';
import { FilterPanel } from '../../../../shared/components/filter-panel/filter-panel';
import { filtersToQuery, SearchFilters } from '../../../../shared/models/search-filters';
import { SearchStore } from '../../data-access/search.store';

/**
 * Phone / tablet filters in a bottom sheet. Edits stay a local draft; the button shows the live count
 * of the draft ("Show 124 results") and applies everything at once (one navigation, one search).
 */
@Component({
  selector: 're-mobile-filters',
  imports: [TranslocoPipe, DrawerModule, ButtonModule, FilterPanel],
  templateUrl: './mobile-filters.html',
  styleUrl: './mobile-filters.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class MobileFilters {
  private readonly store = inject(SearchStore);
  private readonly api = inject(ApiService);
  protected readonly currency = inject(CurrencyService);

  readonly open = model(false);
  protected readonly draft = signal<SearchFilters>({});

  /** Live count of the draft (debounced, background request, no loading bar). */
  protected readonly count = toSignal(
    toObservable(this.draft).pipe(
      debounceTime(350),
      switchMap(f => (this.open()
        ? this.api.get<SearchCountDto>('search/listings/count', filtersToQuery(f), { skipLoading: true, silent: true }).pipe(
            map(c => c.total), catchError(() => of(null)))
        : of(null)))
    ),
    { initialValue: null }
  );

  constructor() {
    // Opening the sheet starts from the applied filters.
    effect(() => {
      if (this.open()) this.draft.set(untracked(() => this.store.filters()));
    });
  }

  protected apply(): void {
    this.store.applyFilters(this.draft());
    this.open.set(false);
  }
}
