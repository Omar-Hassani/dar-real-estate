import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { TextareaModule } from 'primeng/textarea';
import { finalize, of, switchMap } from 'rxjs';
import { ApiService, apiFieldErrors } from '../../../../core/api/api.service';
import { AgencyDto, AgencyUpsertRequest, CityDto, GeoPointDto } from '../../../../core/api/models';
import { LatLng } from '../../../../core/maps/map-provider';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { EMPTY_LOCATION, LocationSelector, LocationValue } from '../../../../shared/components/location-selector/location-selector';
import { MapPicker } from '../../../../shared/components/map-picker/map-picker';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { formatPhone, normalizePhone, phoneValidator } from '../../../../shared/utils/phone';

const governorateRequired = (c: AbstractControl<LocationValue>): ValidationErrors | null =>
  c.value?.governorateId ? null : { placeRequired: true };

/** Create (agency application) or edit the agency profile. Both names are required (the site is bilingual). */
@Component({
  selector: 're-agency-form',
  imports: [ReactiveFormsModule, TranslocoPipe, ButtonModule, InputTextModule, TextareaModule, LocationSelector, MapPicker, FieldError],
  templateUrl: './agency-form.html',
  styleUrl: './agency-form.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AgencyForm {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly reference = inject(ReferenceDataService);
  private readonly fb = inject(NonNullableFormBuilder);

  /** null → create */
  readonly agency = input<AgencyDto | null>(null);
  readonly saved = output<AgencyDto>();

  protected readonly saving = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});
  protected readonly isNew = computed(() => this.agency() === null);

  protected readonly form = this.fb.group({
    nameAr: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(200)]],
    nameEn: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(200)]],
    descriptionAr: ['', Validators.maxLength(2000)],
    descriptionEn: ['', Validators.maxLength(2000)],
    licenseNumber: ['', Validators.maxLength(50)],
    phoneNumber: ['', [Validators.required, phoneValidator]],
    whatsAppNumber: ['', phoneValidator],
    email: ['', [Validators.email, Validators.maxLength(256)]],
    place: this.fb.control<LocationValue>({ ...EMPTY_LOCATION }, governorateRequired),
    addressDetails: ['', Validators.maxLength(500)],
    location: this.fb.control<GeoPointDto | null>(null)
  });

  private readonly placeValue = toSignal(this.form.controls.place.valueChanges, { initialValue: this.form.controls.place.value });
  private readonly cities = toSignal(
    toObservable(computed(() => this.placeValue().governorateId)).pipe(switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });

  protected readonly mapCenter = computed<LatLng | null>(() => {
    const p = this.placeValue();
    return this.cities().find(c => c.id === p.cityId)?.center
      ?? this.reference.governorates().find(g => g.id === p.governorateId)?.center
      ?? null;
  });

  constructor() {
    effect(() => {
      const a = this.agency();
      untracked(() => {
        if (!a) return;
        this.form.reset({
          nameAr: a.nameAr, nameEn: a.nameEn, descriptionAr: a.descriptionAr ?? '', descriptionEn: a.descriptionEn ?? '',
          licenseNumber: a.licenseNumber ?? '', phoneNumber: formatPhone(a.phoneNumber), whatsAppNumber: formatPhone(a.whatsAppNumber),
          email: a.email ?? '', place: { governorateId: a.governorateId, cityId: a.cityId ?? null, neighborhoodId: null },
          addressDetails: a.addressDetails ?? '', location: a.location ?? null
        });
      });
    });
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const text = (s: string) => s.trim() || null;
    const request: AgencyUpsertRequest = {
      nameAr: v.nameAr.trim(), nameEn: v.nameEn.trim(),
      descriptionAr: text(v.descriptionAr), descriptionEn: text(v.descriptionEn),
      licenseNumber: text(v.licenseNumber),
      phoneNumber: normalizePhone(v.phoneNumber)!,
      whatsAppNumber: normalizePhone(v.whatsAppNumber) ?? null,
      email: text(v.email),
      governorateId: v.place.governorateId!,
      cityId: v.place.cityId,
      addressDetails: text(v.addressDetails),
      location: v.location ?? undefined
    };

    this.saving.set(true);
    this.serverErrors.set({});
    const request$ = this.isNew() ? this.api.post<AgencyDto>('agencies', request) : this.api.put<AgencyDto>('agencies/me', request);
    request$.pipe(finalize(() => this.saving.set(false))).subscribe({
      next: agency => {
        this.notify.success(this.isNew() ? 'dashboard.agency.created' : 'dashboard.agency.saved');
        this.form.markAsPristine();
        this.saved.emit(agency);
      },
      error: error => this.serverErrors.set(apiFieldErrors(error))
    });
  }
}
