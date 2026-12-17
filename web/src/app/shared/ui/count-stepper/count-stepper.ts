import { ChangeDetectionStrategy, Component, computed, forwardRef, input, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { Icon } from '../icon/icon';

/**
 * − value + for small integers (rooms, bathrooms, floor). Value: number | null (null = not specified,
 * shown as "—"; the first + starts at `start`). Keyboard: arrows, Home/End, Delete clears.
 */
@Component({
  selector: 're-count-stepper',
  imports: [TranslocoPipe, Icon],
  templateUrl: './count-stepper.html',
  styleUrl: './count-stepper.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => CountStepper), multi: true }]
})
export class CountStepper implements ControlValueAccessor {
  readonly min = input(0);
  readonly max = input(20);
  /** Value used by the first "+" when the field is empty */
  readonly start = input(1);
  readonly label = input.required<string>();
  /** Optional display text for special values, e.g. { 0: 'Ground', -1: 'Basement' } */
  readonly names = input<Record<number, string>>({});

  protected readonly value = signal<number | null>(null);
  protected readonly disabled = signal(false);
  protected readonly display = computed(() => {
    const v = this.value();
    if (v === null) return '—';
    return this.names()[v] ?? String(v);
  });

  private onChange: (value: number | null) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  protected step(delta: 1 | -1): void {
    if (this.disabled()) return;
    const v = this.value();
    const next = v === null ? (delta > 0 ? this.start() : null) : Math.min(this.max(), Math.max(this.min(), v + delta));
    this.set(next);
  }

  protected clear(): void {
    this.set(null);
  }

  protected onKeydown(event: KeyboardEvent): void {
    const map: Record<string, () => void> = {
      ArrowUp: () => this.step(1),
      ArrowRight: () => this.step(1),
      ArrowDown: () => this.step(-1),
      ArrowLeft: () => this.step(-1),
      Home: () => this.set(this.min()),
      End: () => this.set(this.max()),
      Delete: () => this.clear(),
      Backspace: () => this.clear()
    };
    const action = map[event.key];
    if (!action) return;
    event.preventDefault();
    action();
  }

  private set(value: number | null): void {
    if (value === this.value()) return;
    this.value.set(value);
    this.onChange(value);
    this.onTouched();
  }

  writeValue(value: number | null): void { this.value.set(value ?? null); }
  registerOnChange(fn: (value: number | null) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(disabled: boolean): void { this.disabled.set(disabled); }
}
