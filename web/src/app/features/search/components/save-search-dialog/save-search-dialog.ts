import { ChangeDetectionStrategy, Component, effect, inject, input, model, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DialogModule } from 'primeng/dialog';
import { InputTextModule } from 'primeng/inputtext';
import { SelectButtonModule } from 'primeng/selectbutton';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import { finalize } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { CreateSavedSearchRequest, NotificationFrequency, SavedSearchDto } from '../../../../core/api/models';
import { NotifyService } from '../../../../core/services/notify.service';
import { filtersToQuery, SearchFilters, withoutGeo } from '../../../../shared/models/search-filters';
import { FieldError } from '../../../../shared/ui/field-error/field-error';

/** Names the current search and turns on alerts (POST /saved-searches). The map area is not saved. */
@Component({
  selector: 're-save-search-dialog',
  imports: [ReactiveFormsModule, TranslocoPipe, DialogModule, ButtonModule, InputTextModule, ToggleSwitchModule, SelectButtonModule, FieldError],
  templateUrl: './save-search-dialog.html',
  styleUrl: './save-search-dialog.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SaveSearchDialog {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly open = model(false);
  readonly filters = input.required<SearchFilters>();
  readonly suggestedName = input('');

  protected readonly saving = signal(false);
  protected readonly frequencies: NotificationFrequency[] = ['Instant', 'Daily', 'Weekly'];

  protected readonly form = this.fb.group({
    name: ['', [Validators.required, Validators.maxLength(150)]],
    notificationsEnabled: [true],
    frequency: this.fb.control<NotificationFrequency>('Daily')
  });

  constructor() {
    effect(() => {
      if (this.open()) this.form.reset({ name: this.suggestedName().slice(0, 150), notificationsEnabled: true, frequency: 'Daily' });
    });
  }

  protected save(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const request: CreateSavedSearchRequest = {
      name: v.name.trim(),
      filters: filtersToQuery(withoutGeo(this.filters())),
      notificationsEnabled: v.notificationsEnabled,
      frequency: v.frequency
    };
    this.saving.set(true);
    this.api.post<SavedSearchDto>('saved-searches', request)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe(() => {
        this.notify.success('search.saveDialog.saved');
        this.open.set(false);
      });
  }
}
