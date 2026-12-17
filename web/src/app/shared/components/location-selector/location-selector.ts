import { ChangeDetectionStrategy, Component, computed, forwardRef, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ControlValueAccessor, FormsModule, NG_VALUE_ACCESSOR } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { SelectModule } from 'primeng/select';
import { of, switchMap } from 'rxjs';
import { CityDto, NeighborhoodDto } from '../../../core/api/models';
import { ReferenceDataService } from '../../../core/reference-data/reference-data.service';

export interface LocationValue {
  governorateId: number | null;
  cityId: number | null;
  neighborhoodId: number | null;
}

export const EMPTY_LOCATION: LocationValue = { governorateId: null, cityId: null, neighborhoodId: null };

/**
 * Cascading governorate → city → neighborhood. Changing a level clears the levels below.
 * Works with Reactive Forms (formControlName) and with [value] / (valueChange).
 */
@Component({
  selector: 're-location-selector',
  imports: [FormsModule, SelectModule, TranslocoPipe],
  templateUrl: './location-selector.html',
  styleUrl: './location-selector.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => LocationSelector), multi: true }]
})
export class LocationSelector implements ControlValueAccessor {
  private readonly reference = inject(ReferenceDataService);

  readonly showNeighborhood = input(true);
  readonly layout = input<'row' | 'stack'>('stack');
  readonly allowClear = input(true);
  readonly invalid = input(false);

  protected readonly value = signal<LocationValue>(EMPTY_LOCATION);
  protected readonly disabled = signal(false);

  protected readonly governorates = this.reference.governorates;

  protected readonly cities = toSignal(
    toObservable(computed(() => this.value().governorateId)).pipe(
      switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))
    ),
    { initialValue: [] as CityDto[] }
  );

  protected readonly neighborhoods = toSignal(
    toObservable(computed(() => this.value().cityId)).pipe(
      switchMap(id => (id && this.showNeighborhood() ? this.reference.neighborhoods(id) : of([] as NeighborhoodDto[])))
    ),
    { initialValue: [] as NeighborhoodDto[] }
  );

  private onChange: (value: LocationValue) => void = () => undefined;
  protected onTouched: () => void = () => undefined;

  protected setGovernorate(id: number | null): void {
    this.update({ governorateId: id, cityId: null, neighborhoodId: null });
  }

  protected setCity(id: number | null): void {
    this.update({ ...this.value(), cityId: id, neighborhoodId: null });
  }

  protected setNeighborhood(id: number | null): void {
    this.update({ ...this.value(), neighborhoodId: id });
  }

  private update(next: LocationValue): void {
    this.value.set(next);
    this.onChange(next);
  }

  // ControlValueAccessor
  writeValue(value: LocationValue | null): void {
    this.value.set(value ?? EMPTY_LOCATION);
  }
  registerOnChange(fn: (value: LocationValue) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(isDisabled: boolean): void { this.disabled.set(isDisabled); }
}
