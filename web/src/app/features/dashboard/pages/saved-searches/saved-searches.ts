import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { SavedSearchDto, UpdateSavedSearchRequest } from '../../../../core/api/models';
import { NotifyService } from '../../../../core/services/notify.service';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/ui/icon/icon';
import { SavedSearchCard } from '../../components/saved-search-card/saved-search-card';

/** /dashboard/saved-searches — manage searches and their alerts (created from the search page). */
@Component({
  selector: 're-saved-searches',
  imports: [RouterLink, TranslocoPipe, LocalizePipe, EmptyState, Icon, SavedSearchCard],
  templateUrl: './saved-searches.html',
  styleUrl: './saved-searches.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SavedSearches {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);

  protected readonly items = signal<SavedSearchDto[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly busyId = signal<string | null>(null);

  constructor() {
    this.api.get<SavedSearchDto[]>('saved-searches', undefined, { silent: true }).subscribe({
      next: list => this.items.set(list),
      error: () => { this.items.set([]); this.failed.set(true); }
    });
  }

  protected onUpdate(search: SavedSearchDto, change: UpdateSavedSearchRequest): void {
    // Optimistic: the switch / name changes at once and rolls back if the API refuses.
    const before = search;
    this.replace({ ...search, ...this.defined(change) } as SavedSearchDto);
    this.busyId.set(search.id);
    this.api.patch<SavedSearchDto>(`saved-searches/${search.id}`, change, { skipLoading: true })
      .pipe(finalize(() => this.busyId.set(null)))
      .subscribe({
        next: updated => { this.replace(updated); this.notify.success('common.saved'); },
        error: () => this.replace(before)
      });
  }

  protected async onRemove(search: SavedSearchDto): Promise<void> {
    const ok = await this.confirm.ask({ danger: true, title: 'dashboard.savedSearches.deleteTitle', message: 'dashboard.savedSearches.deleteText', params: { name: search.name } });
    if (!ok) return;
    this.busyId.set(search.id);
    this.api.delete(`saved-searches/${search.id}`)
      .pipe(finalize(() => this.busyId.set(null)))
      .subscribe(() => {
        this.items.update(list => (list ?? []).filter(s => s.id !== search.id));
        this.notify.success('dashboard.savedSearches.deleted');
      });
  }

  private replace(search: SavedSearchDto): void {
    this.items.update(list => (list ?? []).map(s => (s.id === search.id ? search : s)));
  }

  private defined(change: UpdateSavedSearchRequest): Partial<SavedSearchDto> {
    return Object.fromEntries(Object.entries(change).filter(([, v]) => v !== null && v !== undefined)) as Partial<SavedSearchDto>;
  }
}
