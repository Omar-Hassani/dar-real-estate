import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { merge, of, startWith, switchMap } from 'rxjs';
import { toObservable } from '@angular/core/rxjs-interop';

/**
 * First validation error of a control (translated, shown after the field is touched),
 * or a server error for that field (already translated by the API).
 */
@Component({
  selector: 're-field-error',
  imports: [TranslocoPipe],
  templateUrl: './field-error.html',
  styleUrl: './field-error.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class FieldError {
  readonly control = input<AbstractControl | null>(null);
  readonly serverError = input<string | null | undefined>(null);

  /** Re-evaluates on value/status changes and when the control is touched. */
  private readonly tick = toSignal(
    toObservable(this.control).pipe(
      switchMap(c => (c ? merge(c.events, of(null)).pipe(startWith(null)) : of(null)))
    )
  );

  protected readonly error = computed(() => {
    this.tick();
    const c = this.control();
    if (!c || !c.errors || !(c.touched || c.dirty)) return null;
    const [key, value] = Object.entries(c.errors)[0];
    return { key: `validation.${key}`, params: (typeof value === 'object' ? value : {}) as Record<string, unknown> };
  });
}
