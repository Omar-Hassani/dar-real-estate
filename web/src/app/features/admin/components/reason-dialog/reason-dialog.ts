import { ChangeDetectionStrategy, Component, effect, inject, input, model, output } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { DatePickerModule } from 'primeng/datepicker';
import { DialogModule } from 'primeng/dialog';
import { TextareaModule } from 'primeng/textarea';
import { FieldError } from '../../../../shared/ui/field-error/field-error';

export interface ReasonResult {
  reason: string;
  note: string | null;
  until: Date | null;
}

/**
 * Asks the moderator for a reason (shown to the user, translated by them if needed), with optional
 * quick presets, an internal note and an end date (temporary ban). Used for reject / unpublish / ban.
 */
@Component({
  selector: 're-reason-dialog',
  imports: [ReactiveFormsModule, TranslocoPipe, ButtonModule, DatePickerModule, DialogModule, TextareaModule, FieldError],
  templateUrl: './reason-dialog.html',
  styleUrl: './reason-dialog.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ReasonDialog {
  private readonly fb = inject(NonNullableFormBuilder);

  readonly open = model(false);
  /** Translation keys */
  readonly title = input.required<string>();
  readonly hint = input<string | null>(null);
  readonly confirmLabel = input('common.confirm');
  /** Translated preset reasons (chips that fill the text) */
  readonly presets = input<string[]>([]);
  readonly withNote = input(false);
  readonly withUntil = input(false);
  readonly maxLength = input(1000);
  readonly busy = input(false);
  readonly danger = input(true);

  readonly confirmed = output<ReasonResult>();

  protected readonly minDate = new Date(Date.now() + 3600_000);

  protected readonly form = this.fb.group({
    reason: ['', [Validators.required, Validators.maxLength(1000)]],
    note: ['', Validators.maxLength(2000)],
    until: this.fb.control<Date | null>(null)
  });

  constructor() {
    effect(() => {
      if (this.open()) this.form.reset({ reason: '', note: '', until: null });
    });
  }

  protected usePreset(text: string): void {
    this.form.controls.reason.setValue(text);
    this.form.controls.reason.markAsDirty();
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.busy()) return;
    const v = this.form.getRawValue();
    this.confirmed.emit({ reason: v.reason.trim().slice(0, this.maxLength()), note: v.note.trim() || null, until: v.until });
  }
}
