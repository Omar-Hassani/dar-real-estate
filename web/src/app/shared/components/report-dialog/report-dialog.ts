import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DialogModule } from 'primeng/dialog';
import { RadioButtonModule } from 'primeng/radiobutton';
import { TextareaModule } from 'primeng/textarea';
import { finalize } from 'rxjs';
import { ApiService } from '../../../core/api/api.service';
import { CreateReportRequest } from '../../../core/api/models';
import { ReferenceDataService } from '../../../core/reference-data/reference-data.service';
import { NotifyService } from '../../../core/services/notify.service';
import { FieldError } from '../../ui/field-error/field-error';

export interface ReportTarget {
  kind: 'listing' | 'user' | 'conversation';
  id: string;
}

/** Report a listing or an advertiser (reasons come from the lookups, filtered by what they apply to). */
@Component({
  selector: 're-report-dialog',
  imports: [ReactiveFormsModule, TranslocoPipe, DialogModule, ButtonModule, RadioButtonModule, TextareaModule, FieldError],
  templateUrl: './report-dialog.html',
  styleUrl: './report-dialog.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ReportDialog {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly reference = inject(ReferenceDataService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly open = model(false);
  readonly target = input.required<ReportTarget>();

  protected readonly sending = signal(false);
  protected readonly maxDetails = 1000;

  protected readonly reasons = computed(() => {
    const kind = this.target().kind;
    return this.reference.reportReasons().filter(r => (kind === 'listing' ? r.appliesToListing : r.appliesToUser));
  });

  protected readonly form = this.fb.group({
    reasonId: this.fb.control<number | null>(null, Validators.required),
    details: ['', Validators.maxLength(this.maxDetails)]
  });

  constructor() {
    effect(() => {
      if (this.open()) this.form.reset({ reasonId: null, details: '' });
    });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.sending()) return;

    const { reasonId, details } = this.form.getRawValue();
    const request: CreateReportRequest = { reasonId: reasonId!, details: details.trim() || null };
    const target = this.target();
    // A conversation is reported as its other participant (user reasons), at its own endpoint.
    const path = target.kind === 'conversation'
      ? `conversations/${target.id}/report`
      : `${target.kind === 'listing' ? 'listings' : 'users'}/${target.id}/reports`;

    this.sending.set(true);
    this.api.post(path, request)
      .pipe(finalize(() => this.sending.set(false)))
      .subscribe(() => {
        this.notify.success('components.report.sent');
        this.open.set(false);
      });
  }
}
