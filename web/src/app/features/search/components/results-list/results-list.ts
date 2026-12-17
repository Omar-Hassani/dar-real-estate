import { ChangeDetectionStrategy, Component, computed, ElementRef, effect, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { InfiniteScrollDirective } from '../../../../shared/directives/infinite-scroll.directive';
import { PropertyCard } from '../../../../shared/components/property-card/property-card';
import { filtersToParams } from '../../../../shared/models/search-filters';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { SkeletonCard } from '../../../../shared/ui/skeleton-card/skeleton-card';
import { SearchStore } from '../../data-access/search.store';

/** Result cards (grid or list) with skeletons, empty state and infinite scroll. */
@Component({
  selector: 're-results-list',
  imports: [RouterLink, TranslocoPipe, PropertyCard, SkeletonCard, EmptyState, InfiniteScrollDirective],
  templateUrl: './results-list.html',
  styleUrl: './results-list.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ResultsList {
  protected readonly store = inject(SearchStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Narrow column next to the map. */
  readonly compact = input(false);
  readonly saveSearch = output<void>();

  protected readonly layout = computed(() => (this.store.view() === 'list' ? 'list' : 'grid'));
  protected readonly placeholders = Array.from({ length: 6 }, (_, i) => i);

  /** Crawlable link to the next page (bots don't scroll). */
  protected readonly nextPageParams = computed(() => ({ ...filtersToParams(this.store.filters()), page: this.store.page() + 1 }));

  constructor() {
    // Marker clicked on the map → bring its card into view.
    effect(() => {
      const id = this.store.selectedId();
      if (!id) return;
      this.host.nativeElement.querySelector(`[data-id="${id}"]`)?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    });
  }
}
