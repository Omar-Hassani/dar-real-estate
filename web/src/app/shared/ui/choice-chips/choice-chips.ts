import { ChangeDetectionStrategy, Component, computed, forwardRef, input, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { Icon } from '../icon/icon';

export interface ChoiceOption<T> {
  value: T;
  /** Already translated */
  label: string;
  icon?: string | null;
  hint?: string | null;
}

/**
 * Pill buttons for small option sets (offer type, finishing, power backup...).
 * Single choice → value T | null (click again to clear when `allowEmpty`); multiple → T[].
 * Accessible as a radiogroup / group of toggle buttons. Works with Reactive Forms.
 */
@Component({
  selector: 're-choice-chips',
  imports: [Icon],
  templateUrl: './choice-chips.html',
  styleUrl: './choice-chips.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => ChoiceChips), multi: true }],
  host: { '[class.cards]': "variant() === 'cards'", '[class.invalid]': 'invalid()' }
})
export class ChoiceChips<T = unknown> implements ControlValueAccessor {
  readonly options = input.required<ChoiceOption<T>[]>();
  readonly multiple = input(false);
  readonly allowEmpty = input(false);
  /** chips: compact pills; cards: larger tiles with an icon (property types) */
  readonly variant = input<'chips' | 'cards'>('chips');
  readonly ariaLabel = input<string | null>(null);
  readonly invalid = input(false);

  protected readonly value = signal<T | T[] | null>(null);
  protected readonly disabled = signal(false);
  protected readonly selected = computed(() => {
    const v = this.value();
    return new Set<T>(Array.isArray(v) ? v : v === null || v === undefined ? [] : [v]);
  });

  private onChange: (value: T | T[] | null) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  protected toggle(option: ChoiceOption<T>): void {
    if (this.disabled()) return;
    let next: T | T[] | null;
    if (this.multiple()) {
      const current = new Set(this.selected());
      if (current.has(option.value)) current.delete(option.value);
      else current.add(option.value);
      // Keep the options' order (stable payloads, e.g. ["Solar","Amperes"]).
      next = this.options().map(o => o.value).filter(v => current.has(v));
    } else {
      next = this.selected().has(option.value) ? (this.allowEmpty() ? null : option.value) : option.value;
    }
    this.value.set(next);
    this.onChange(next);
    this.onTouched();
  }

  /** Arrow keys move between options inside the group (roving focus). */
  protected onKeydown(event: KeyboardEvent, index: number): void {
    const keys = ['ArrowRight', 'ArrowLeft', 'ArrowDown', 'ArrowUp'];
    if (!keys.includes(event.key)) return;
    event.preventDefault();
    const buttons = Array.from((event.currentTarget as HTMLElement).parentElement!.querySelectorAll<HTMLButtonElement>('button'));
    const rtl = getComputedStyle(event.currentTarget as HTMLElement).direction === 'rtl';
    const forward = event.key === 'ArrowDown' || event.key === (rtl ? 'ArrowLeft' : 'ArrowRight');
    const next = (index + (forward ? 1 : -1) + buttons.length) % buttons.length;
    buttons[next]?.focus();
  }

  writeValue(value: T | T[] | null): void {
    this.value.set(this.multiple() ? (Array.isArray(value) ? value : []) : (value ?? null));
  }
  registerOnChange(fn: (value: T | T[] | null) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(disabled: boolean): void { this.disabled.set(disabled); }
}
