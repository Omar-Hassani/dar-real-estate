import { computed, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormGroup, NonNullableFormBuilder, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { del, get, set } from 'idb-keyval';
import { catchError, concatMap, debounceTime, EMPTY, filter, finalize, map, Observable, of, startWith, switchMap, tap, throwError } from 'rxjs';
import { ApiService, apiFieldErrors } from '../../../core/api/api.service';
import {
  DirectionFlag, FinishingType, FurnishingStatus, GeoPointDto, ListingEditDto, ListingStatus, ListingStatusDto,
  ListingUpsertRequest, MediaDto, OfferType, PowerBackupFlag, RentPeriod, WaterSourceFlag
} from '../../../core/api/models';
import { AuthService } from '../../../core/auth/auth.service';
import { ReferenceDataService } from '../../../core/reference-data/reference-data.service';
import { PlatformService } from '../../../core/services/platform.service';
import { EMPTY_LOCATION, LocationValue } from '../../../shared/components/location-selector/location-selector';

export type EditorStep = 'basics' | 'details' | 'location' | 'pricing' | 'photos' | 'review';
export const EDITOR_STEPS: readonly EditorStep[] = ['basics', 'details', 'location', 'pricing', 'photos', 'review'];
/** Steps whose data the API needs to create the draft (photos need an existing listing). */
export const FORM_STEPS = ['basics', 'details', 'location', 'pricing'] as const;
export type FormStep = (typeof FORM_STEPS)[number];

export type SaveState = 'idle' | 'saving' | 'saved' | 'error';

/** Content of a draft kept in the browser before the listing exists on the server. */
interface LocalDraft {
  version: 1;
  savedAt: string;
  step: EditorStep;
  value: EditorValue;
}

export type EditorValue = ReturnType<ListingEditorService['form']['getRawValue']>;

const AUTOSAVE_STATUSES: ListingStatus[] = ['Draft', 'Rejected'];
const LOCAL_DRAFT_DAYS = 30;

// ---------- Validators (mirror the API rules so most errors are caught before sending) ----------

const httpUrl: ValidatorFn = control => {
  const v = ((control.value as string | null) ?? '').trim();
  return !v || /^https?:\/\/\S+$/i.test(v) ? null : { url: true };
};

const titleRules: ValidatorFn = group => {
  const ar = (group.get('titleAr')?.value as string ?? '').trim();
  const en = (group.get('titleEn')?.value as string ?? '').trim();
  return ar || en ? null : { titleRequired: true };
};

const floorOrder: ValidatorFn = group => {
  const floor = group.get('floor')?.value as number | null;
  const total = group.get('totalFloors')?.value as number | null;
  return floor !== null && total !== null && floor > total ? { floorOrder: true } : null;
};

const placeRequired: ValidatorFn = (control: AbstractControl<LocationValue>): ValidationErrors | null =>
  control.value?.governorateId && control.value?.cityId ? null : { placeRequired: true };

const optionalLength = (min: number, max: number): ValidatorFn => control => {
  const v = ((control.value as string | null) ?? '').trim();
  if (!v) return null;
  if (v.length < min) return { minlength: { requiredLength: min, actualLength: v.length } };
  if (v.length > max) return { maxlength: { requiredLength: max, actualLength: v.length } };
  return null;
};

/**
 * State of one listing editor (provided by the editor page; the step components inject it).
 *
 * Saving strategy:
 *  - before the listing exists: the whole form is kept in IndexedDB (restored if the page is closed);
 *  - the server draft is created when the four form steps are valid (photos need a listing id);
 *  - after that, Draft / Rejected listings autosave to the API (debounced); Published / pending listings
 *    are saved explicitly, because content changes send a published listing back to review.
 */
@Injectable()
export class ListingEditorService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly reference = inject(ReferenceDataService);
  private readonly platform = inject(PlatformService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly maxYear = new Date().getFullYear() + 5;

  readonly form = this.fb.group({
    basics: this.fb.group({
      offerType: this.fb.control<OfferType | null>(null, Validators.required),
      rentPeriod: this.fb.control<RentPeriod | null>(null),
      propertyTypeId: this.fb.control<number | null>(null, Validators.required)
    }),
    details: this.fb.group({
      area: this.fb.control<number | null>(null, [Validators.required, Validators.min(1), Validators.max(9_999_999)]),
      plotArea: this.fb.control<number | null>(null, [Validators.min(1), Validators.max(99_999_999)]),
      bedrooms: this.fb.control<number | null>(null, [Validators.min(0), Validators.max(50)]),
      bathrooms: this.fb.control<number | null>(null, [Validators.min(0), Validators.max(30)]),
      livingRooms: this.fb.control<number | null>(null, [Validators.min(0), Validators.max(20)]),
      floor: this.fb.control<number | null>(null, [Validators.min(-5), Validators.max(200)]),
      totalFloors: this.fb.control<number | null>(null, [Validators.min(1), Validators.max(200)]),
      buildYear: this.fb.control<number | null>(null, [Validators.min(1800), Validators.max(this.maxYear)]),
      direction: this.fb.control<DirectionFlag[]>([]),
      finishing: this.fb.control<FinishingType | null>(null),
      furnishing: this.fb.control<FurnishingStatus>('Unfurnished'),
      ownershipTypeId: this.fb.control<number | null>(null),
      electricityHours: this.fb.control<number | null>(null, [Validators.min(0), Validators.max(24)]),
      powerBackup: this.fb.control<PowerBackupFlag[]>([]),
      waterSource: this.fb.control<WaterSourceFlag[]>([]),
      amenityIds: this.fb.control<number[]>([])
    }, { validators: floorOrder }),
    location: this.fb.group({
      place: this.fb.control<LocationValue>({ ...EMPTY_LOCATION }, placeRequired),
      addressDetails: ['', Validators.maxLength(500)],
      point: this.fb.control<GeoPointDto | null>(null),
      hideExactLocation: [true]
    }),
    pricing: this.fb.group({
      price: this.fb.control<number | null>(null, [Validators.required, Validators.min(1), Validators.max(999_999_999_999)]),
      currencyId: this.fb.control<number | null>(null, Validators.required),
      isNegotiable: [false],
      advancePaymentMonths: this.fb.control<number | null>(null, [Validators.min(1), Validators.max(24)]),
      titleAr: ['', optionalLength(5, 200)],
      titleEn: ['', optionalLength(5, 200)],
      descriptionAr: ['', Validators.maxLength(4000)],
      descriptionEn: ['', Validators.maxLength(4000)],
      virtualTourUrl: ['', [Validators.maxLength(500), httpUrl]]
    }, { validators: titleRules })
  });

  // ---------- State ----------
  readonly listingId = signal<string | null>(null);
  readonly status = signal<ListingStatus | null>(null);
  readonly rejectionReason = signal<string | null>(null);
  readonly referenceNumber = signal<number | null>(null);
  readonly slug = signal<string | null>(null);
  readonly media = signal<MediaDto[]>([]);
  readonly saveState = signal<SaveState>('idle');
  readonly lastSavedAt = signal<Date | null>(null);
  /** Form changed since the last successful server save. */
  readonly unsaved = signal(false);
  readonly busy = signal<'creating' | 'saving' | 'submitting' | null>(null);
  /** Draft found in this browser (offered for restore when starting a new listing). */
  readonly localDraft = signal<LocalDraft | null>(null);
  /** Server field errors ("titleAr" → message), shown under the matching fields. */
  readonly serverErrors = signal<Record<string, string>>({});
  /** Set by the page so the browser draft reopens on the step the user was on. */
  currentStep: EditorStep = 'basics';

  /** Raw value as a signal (steps derive what to show from it). */
  readonly value = toSignal(this.form.valueChanges.pipe(startWith(null), map(() => this.form.getRawValue())), {
    initialValue: this.form.getRawValue()
  });

  readonly propertyType = computed(() =>
    this.reference.propertyTypes().find(t => t.id === this.value().basics.propertyTypeId) ?? null);
  readonly isRent = computed(() => this.value().basics.offerType === 'Rent');
  readonly isNew = computed(() => this.listingId() === null);
  readonly autosaves = computed(() => this.listingId() !== null && AUTOSAVE_STATUSES.includes(this.status() ?? 'Draft'));
  readonly canSubmit = computed(() => this.status() === null || AUTOSAVE_STATUSES.includes(this.status()!));
  readonly usdCurrencyId = computed(() => this.reference.lookups()?.currencies.find(c => c.code === 'USD')?.id ?? null);

  constructor() {
    // Rent-only fields follow the offer type.
    this.form.controls.basics.controls.offerType.valueChanges.pipe(takeUntilDestroyed()).subscribe(offer => {
      const rentPeriod = this.form.controls.basics.controls.rentPeriod;
      rentPeriod.setValidators(offer === 'Rent' ? Validators.required : null);
      if (offer === 'Rent' && !rentPeriod.value) rentPeriod.setValue('Monthly');
      if (offer !== 'Rent') rentPeriod.setValue(null);
      rentPeriod.updateValueAndValidity();
      if (offer !== 'Rent') this.form.controls.pricing.controls.advancePaymentMonths.setValue(null);
    });

    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.unsaved.set(true);
      if (Object.keys(this.serverErrors()).length) this.serverErrors.set({});
    });

    // Browser draft (new listings only — once the listing exists the server keeps the draft).
    this.form.valueChanges.pipe(
      debounceTime(800),
      filter(() => this.isNew() && this.platform.isBrowser && this.form.dirty),
      takeUntilDestroyed()
    ).subscribe(() => void this.saveLocal());

    // Server autosave for drafts / rejected listings.
    this.form.valueChanges.pipe(
      debounceTime(2500),
      filter(() => this.autosaves() && this.unsaved() && this.stepsValid(FORM_STEPS) && this.busy() === null),
      concatMap(() => this.save().pipe(catchError(() => EMPTY))),
      takeUntilDestroyed()
    ).subscribe();
  }

  // ---------- Loading ----------

  /** New listing: default currency (USD) and a draft offer if one exists in this browser. */
  async startNew(): Promise<void> {
    const usd = this.usdCurrencyId();
    if (usd) this.form.controls.pricing.controls.currencyId.setValue(usd, { emitEvent: false });
    this.unsaved.set(false);
    if (!this.platform.isBrowser) return;
    try {
      const draft = await get<LocalDraft>(this.localKey());
      const fresh = draft && Date.now() - new Date(draft.savedAt).getTime() < LOCAL_DRAFT_DAYS * 864e5;
      if (fresh) this.localDraft.set(draft);
      else if (draft) await del(this.localKey());
    } catch {
      // IndexedDB unavailable (private mode): drafts simply aren't kept.
    }
  }

  /** Default currency once the lookups arrive (they may load after the page). */
  ensureCurrency(): void {
    const control = this.form.controls.pricing.controls.currencyId;
    if (control.value === null && this.usdCurrencyId()) control.setValue(this.usdCurrencyId(), { emitEvent: false });
  }

  load(id: string): Observable<ListingEditDto> {
    return this.api.get<ListingEditDto>(`listings/${id}/edit`, undefined, { silent: true }).pipe(tap(dto => this.apply(dto)));
  }

  restoreLocal(): EditorStep {
    const draft = this.localDraft();
    if (!draft) return 'basics';
    this.patch(draft.value);
    this.form.markAsDirty();
    this.localDraft.set(null);
    return draft.step === 'photos' || draft.step === 'review' ? 'pricing' : draft.step;
  }

  async discardLocal(): Promise<void> {
    this.localDraft.set(null);
    try { await del(this.localKey()); } catch { /* ignore */ }
  }

  // ---------- Saving ----------

  /** POST: creates the draft (all four form steps valid). */
  create(): Observable<ListingEditDto> {
    this.busy.set('creating');
    return this.api.post<ListingEditDto>('listings', this.toRequest()).pipe(
      tap(dto => {
        this.apply(dto, false);
        void this.discardLocal();
      }),
      catchError(error => this.fail(error)),
      finalize(() => this.busy.set(null))
    );
  }

  /** PUT: saves the form (autosave or explicit). Returns whether a published listing went back to review. */
  save(): Observable<{ sentToReview: boolean }> {
    const id = this.listingId();
    if (!id) return of({ sentToReview: false });
    const before = this.status();
    this.saveState.set('saving');
    this.busy.set('saving');
    return this.api.put<ListingEditDto>(`listings/${id}`, this.toRequest(), { skipLoading: true }).pipe(
      map(dto => {
        this.status.set(dto.status);
        this.slug.set(dto.slug);
        this.unsaved.set(false);
        this.saveState.set('saved');
        this.lastSavedAt.set(new Date());
        return { sentToReview: before === 'Published' && dto.status === 'PendingReview' };
      }),
      catchError(error => { this.saveState.set('error'); return this.fail(error); }),
      finalize(() => this.busy.set(null))
    );
  }

  /** Saves pending changes, then sends the listing to moderation. */
  submit(): Observable<ListingStatusDto> {
    const id = this.listingId();
    if (!id) return EMPTY;
    const pending = this.unsaved() ? this.save() : of({ sentToReview: false });
    return pending.pipe(
      switchMap(() => {
        this.busy.set('submitting');
        return this.api.post<ListingStatusDto>(`listings/${id}/submit`);
      }),
      tap(result => this.status.set(result.status)),
      finalize(() => this.busy.set(null))
    );
  }

  // ---------- Validation helpers ----------

  group(step: FormStep): FormGroup {
    return this.form.controls[step] as FormGroup;
  }

  stepsValid(steps: readonly FormStep[]): boolean {
    return steps.every(s => this.group(s).valid);
  }

  /** Marks the step's fields as touched (shows errors) and returns whether it is valid. */
  validateStep(step: FormStep): boolean {
    const group = this.group(step);
    group.markAllAsTouched();
    group.updateValueAndValidity();
    return group.valid;
  }

  firstInvalidStep(): FormStep | null {
    return FORM_STEPS.find(s => this.group(s).invalid) ?? null;
  }

  // ---------- Mapping ----------

  toRequest(): ListingUpsertRequest {
    const v = this.form.getRawValue();
    const type = this.propertyType();
    const rooms = type?.supportsRooms ?? true;
    const floors = type?.supportsFloors ?? true;
    const text = (s: string) => s.trim() || null;

    return {
      offerType: v.basics.offerType!,
      rentPeriod: v.basics.offerType === 'Rent' ? (v.basics.rentPeriod ?? undefined) : undefined,
      propertyTypeId: v.basics.propertyTypeId!,

      area: v.details.area!,
      plotArea: v.details.plotArea,
      bedrooms: rooms ? v.details.bedrooms : null,
      bathrooms: rooms ? v.details.bathrooms : null,
      livingRooms: rooms ? v.details.livingRooms : null,
      floor: floors ? v.details.floor : null,
      totalFloors: v.details.totalFloors,
      buildYear: v.details.buildYear,
      direction: v.details.direction,
      finishing: v.details.finishing ?? undefined,
      furnishing: v.details.furnishing,
      ownershipTypeId: v.details.ownershipTypeId,
      electricityHours: v.details.electricityHours,
      powerBackup: v.details.powerBackup,
      waterSource: v.details.waterSource,
      amenityIds: v.details.amenityIds,

      governorateId: v.location.place.governorateId!,
      cityId: v.location.place.cityId!,
      neighborhoodId: v.location.place.neighborhoodId,
      addressDetails: text(v.location.addressDetails),
      location: v.location.point ?? undefined,
      hideExactLocation: v.location.hideExactLocation,

      price: v.pricing.price!,
      currencyId: v.pricing.currencyId!,
      isNegotiable: v.pricing.isNegotiable,
      advancePaymentMonths: v.basics.offerType === 'Rent' ? v.pricing.advancePaymentMonths : null,
      titleAr: text(v.pricing.titleAr),
      titleEn: text(v.pricing.titleEn),
      descriptionAr: text(v.pricing.descriptionAr),
      descriptionEn: text(v.pricing.descriptionEn),
      virtualTourUrl: text(v.pricing.virtualTourUrl)
    };
  }

  private apply(dto: ListingEditDto, patchForm = true): void {
    this.listingId.set(dto.id);
    this.status.set(dto.status);
    this.rejectionReason.set(dto.rejectionReason ?? null);
    this.referenceNumber.set(dto.referenceNumber);
    this.slug.set(dto.slug);
    this.media.set(dto.media);
    if (patchForm) this.patch(this.fromRequest(dto.data));
    this.form.markAsPristine();
    this.unsaved.set(false);
    this.saveState.set('saved');
    this.lastSavedAt.set(new Date());
  }

  private fromRequest(d: ListingEditDto['data']): EditorValue {
    return {
      basics: { offerType: d.offerType, rentPeriod: d.rentPeriod ?? null, propertyTypeId: d.propertyTypeId },
      details: {
        area: d.area, plotArea: d.plotArea ?? null, bedrooms: d.bedrooms ?? null, bathrooms: d.bathrooms ?? null,
        livingRooms: d.livingRooms ?? null, floor: d.floor ?? null, totalFloors: d.totalFloors ?? null, buildYear: d.buildYear ?? null,
        direction: d.direction ?? [], finishing: d.finishing ?? null, furnishing: d.furnishing ?? 'Unfurnished',
        ownershipTypeId: d.ownershipTypeId ?? null, electricityHours: d.electricityHours ?? null,
        powerBackup: d.powerBackup ?? [], waterSource: d.waterSource ?? [], amenityIds: d.amenityIds ?? []
      },
      location: {
        place: { governorateId: d.governorateId, cityId: d.cityId, neighborhoodId: d.neighborhoodId ?? null },
        addressDetails: d.addressDetails ?? '',
        point: d.location ?? null,
        hideExactLocation: d.hideExactLocation
      },
      pricing: {
        price: d.price, currencyId: d.currencyId, isNegotiable: d.isNegotiable, advancePaymentMonths: d.advancePaymentMonths ?? null,
        titleAr: d.titleAr ?? '', titleEn: d.titleEn ?? '', descriptionAr: d.descriptionAr ?? '', descriptionEn: d.descriptionEn ?? '',
        virtualTourUrl: d.virtualTourUrl ?? ''
      }
    };
  }

  /** Sets the whole form without triggering the rent-period side effects twice. */
  private patch(value: EditorValue): void {
    this.form.controls.basics.patchValue(value.basics);
    this.form.patchValue({ details: value.details, location: value.location, pricing: value.pricing });
  }

  private async saveLocal(): Promise<void> {
    const draft: LocalDraft = { version: 1, savedAt: new Date().toISOString(), step: this.currentStep, value: this.form.getRawValue() };
    try { await set(this.localKey(), draft); } catch { /* storage full / unavailable */ }
  }


  private localKey(): string {
    return `listing-draft:new:${this.auth.user()?.id ?? 'anonymous'}`;
  }

  private fail(error: unknown): Observable<never> {
    this.serverErrors.set(apiFieldErrors(error));
    return throwError(() => error);
  }
}
