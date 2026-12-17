import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { SelectModule } from 'primeng/select';
import { LISTING_SORTS, ListingSort } from '../../../../core/api/models';
import { CurrencyService } from '../../../../core/services/currency.service';
import { Icon, IconName } from '../../../../shared/ui/icon/icon';
import { SearchStore, ViewMode } from '../../data-access/search.store';

/** Title + result count, sort, view mode, filters (mobile) and "save search". */
@Component({
  selector: 're-search-toolbar',
  imports: [FormsModule, TranslocoPipe, SelectModule, Icon],
  templateUrl: './search-toolbar.html',
  styleUrl: './search-toolbar.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SearchToolbar {
  protected readonly store = inject(SearchStore);
  protected readonly currency = inject(CurrencyService);

  readonly title = input.required<string>();
  /** When the filter sidebar is visible (large screens, grid/list views) the button is hidden there. */
  readonly filtersInSidebar = input(true);
  readonly openFilters = output<void>();
  readonly saveSearch = output<void>();

  /** "Nearest" needs a location: offered only when the search has one. */
  protected sorts(): ListingSort[] {
    return this.store.filters().lat != null ? LISTING_SORTS : LISTING_SORTS.filter(s => s !== 'Nearest');
  }

  protected readonly views: { value: ViewMode; icon: IconName; desktopOnly?: boolean }[] = [
    { value: 'grid', icon: 'grid' },
    { value: 'list', icon: 'list' },
    { value: 'map', icon: 'map' },
    { value: 'split', icon: 'layers', desktopOnly: true }
  ];
}
