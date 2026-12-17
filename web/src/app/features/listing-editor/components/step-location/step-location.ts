import { ChangeDetectionStrategy, Component, computed, effect, inject, untracked, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { InputTextModule } from 'primeng/inputtext';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import { catchError, distinctUntilChanged, EMPTY, of, switchMap } from 'rxjs';
import { CityDto, GeoPointDto } from '../../../../core/api/models';
import { LatLng } from '../../../../core/maps/map-provider';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { LocationSelector } from '../../../../shared/components/location-selector/location-selector';
import { MapPicker } from '../../../../shared/components/map-picker/map-picker';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingEditorService } from '../../data-access/listing-editor.service';

/**
 * Step 3 — governorate / city / neighborhood, address, and the pin on the map.
 * Choosing a city moves the map there; dropping the pin first fills governorate and city for you.
 * "Hide exact location" is on by default (privacy): visitors then see an area, not the building.
 */
@Component({
  selector: 're-step-location',
  imports: [ReactiveFormsModule, TranslocoPipe, InputTextModule, ToggleSwitchModule, LocationSelector, MapPicker, FieldError, Icon],
  templateUrl: './step-location.html',
  styleUrl: './step-location.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepLocation {
  protected readonly editor = inject(ListingEditorService);
  private readonly reference = inject(ReferenceDataService);

  protected readonly group = this.editor.form.controls.location;
  private readonly picker = viewChild(MapPicker);

  private readonly place = computed(() => this.editor.value().location.place);

  private readonly cities = toSignal(
    toObservable(computed(() => this.place().governorateId)).pipe(
      distinctUntilChanged(),
      switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });

  /** Where the map opens when there is no pin yet: the chosen city, else the governorate. */
  protected readonly fallbackCenter = computed<LatLng | null>(() => {
    const place = this.place();
    const city = this.cities().find(c => c.id === place.cityId);
    if (city?.center) return city.center;
    return this.reference.governorates().find(g => g.id === place.governorateId)?.center ?? null;
  });

  constructor() {
    // A newly chosen city recenters the map (only while there is no pin).
    effect(() => {
      const center = this.fallbackCenter();
      if (center) untracked(() => this.picker()?.recenter(center));
    });
  }

  /** Pin first, address later: fill governorate / city / neighborhood from the point when they are empty. */
  protected onPicked(point: GeoPointDto): void {
    const control = this.group.controls.place;
    if (control.value.cityId) return;
    this.reference.resolve(point.lat, point.lng).pipe(catchError(() => EMPTY)).subscribe(resolved => {
      if (!resolved.governorateId || control.value.cityId) return;
      control.setValue({
        governorateId: resolved.governorateId,
        cityId: resolved.cityId ?? null,
        neighborhoodId: resolved.neighborhoodId ?? null
      });
      control.markAsDirty();
      if (!this.group.controls.addressDetails.value && resolved.address) {
        this.group.controls.addressDetails.setValue(resolved.address.slice(0, 500));
      }
    });
  }
}
