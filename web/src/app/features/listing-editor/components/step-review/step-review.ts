import { NgOptimizedImage } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, output } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { of, switchMap } from 'rxjs';
import { CityDto } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { EditorStep, ListingEditorService } from '../../data-access/listing-editor.service';

interface ReviewRow { label: string; value: string }
interface ReviewBlock { step: EditorStep; title: string; rows: ReviewRow[]; valid: boolean }

/** Step 6 — everything at a glance with "edit" links, and the checklist before sending to review. */
@Component({
  selector: 're-step-review',
  imports: [NgOptimizedImage, TranslocoPipe, Icon],
  templateUrl: './step-review.html',
  styleUrl: './step-review.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepReview {
  protected readonly editor = inject(ListingEditorService);
  private readonly reference = inject(ReferenceDataService);
  private readonly currency = inject(CurrencyService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  readonly edit = output<EditorStep>();

  private readonly cities = toSignal(
    toObservable(computed(() => this.editor.value().location.place.governorateId)).pipe(
      switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });

  protected readonly cover = computed(() => {
    const media = this.editor.media();
    const m = media.find(x => x.isPrimary) ?? media[0];
    return m?.thumbnailUrl ?? m?.url ?? null;
  });

  protected readonly blocks = computed<ReviewBlock[]>(() => {
    this.language.lang();
    const v = this.editor.value();
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const n = (x: number) => this.currency.number(x);
    const list = (items: string[]) => items.join(this.language.lang() === 'ar' ? '، ' : ', ');
    const dash = '—';
    const type = this.editor.propertyType();
    const code = this.reference.lookups()?.currencies.find(c => c.id === v.pricing.currencyId)?.code === 'SYP' ? 'SYP' : 'USD';
    const governorate = this.reference.governorates().find(g => g.id === v.location.place.governorateId)?.name;
    const city = this.cities().find(c => c.id === v.location.place.cityId)?.name;
    const d = v.details;

    const rows = (pairs: [string, string | null | undefined | false][]): ReviewRow[] =>
      pairs.filter(([, value]) => value).map(([label, value]) => ({ label: t(label), value: value as string }));

    return [
      {
        step: 'basics', title: t('editor.steps.basics'), valid: this.editor.group('basics').valid,
        rows: rows([
          ['listing.facts.offer', v.basics.offerType
            ? t(`enums.OfferType.${v.basics.offerType}`) + (v.basics.rentPeriod ? ` (${t(`enums.RentPeriod.${v.basics.rentPeriod}`)})` : '')
            : dash],
          ['listing.facts.type', type?.name ?? dash]
        ])
      },
      {
        step: 'details', title: t('editor.steps.details'), valid: this.editor.group('details').valid,
        rows: rows([
          ['listing.facts.area', d.area ? `${n(d.area)} ${t('common.sqm')}` : dash],
          ['listing.facts.plotArea', d.plotArea ? `${n(d.plotArea)} ${t('common.sqm')}` : null],
          ['listing.facts.bedrooms', d.bedrooms != null ? n(d.bedrooms) : null],
          ['listing.facts.bathrooms', d.bathrooms != null ? n(d.bathrooms) : null],
          ['listing.facts.floor', d.floor != null ? n(d.floor) : null],
          ['listing.facts.finishing', d.finishing ? t(`enums.FinishingType.${d.finishing}`) : null],
          ['listing.facts.ownership', this.reference.ownershipTypes().find(o => o.id === d.ownershipTypeId)?.name],
          ['listing.facts.electricity', d.electricityHours != null ? t('listing.facts.hoursPerDay', { count: d.electricityHours }) : null],
          ['listing.facts.powerBackup', d.powerBackup.length ? list(d.powerBackup.map(p => t(`enums.PowerBackup.${p}`))) : null],
          ['listing.facts.water', d.waterSource.length ? list(d.waterSource.map(w => t(`enums.WaterSource.${w}`))) : null],
          ['listing.sections.amenities', d.amenityIds.length ? t('editor.review.amenitiesCount', { count: d.amenityIds.length }) : null]
        ])
      },
      {
        step: 'location', title: t('editor.steps.location'), valid: this.editor.group('location').valid,
        rows: rows([
          ['editor.review.place', [city, governorate !== city ? governorate : null].filter(Boolean).join(this.language.lang() === 'ar' ? '، ' : ', ') || dash],
          ['editor.location.addressDetails', v.location.addressDetails.trim() || null],
          ['editor.review.map', v.location.point
            ? t(v.location.hideExactLocation ? 'editor.review.mapApproximate' : 'editor.review.mapExact')
            : t('editor.review.mapNone')]
        ])
      },
      {
        step: 'pricing', title: t('editor.steps.pricing'), valid: this.editor.group('pricing').valid,
        rows: rows([
          ['editor.review.price', v.pricing.price
            ? this.currency.money(v.pricing.price, code) + (v.pricing.isNegotiable ? ` · ${t('common.negotiable')}` : '')
            : dash],
          ['editor.review.titleAr', v.pricing.titleAr.trim() || null],
          ['editor.review.titleEn', v.pricing.titleEn.trim() || null],
          ['listing.sections.description', (v.pricing.descriptionAr || v.pricing.descriptionEn).trim()
            ? t('editor.review.descriptionChars', { count: n((v.pricing.descriptionAr || v.pricing.descriptionEn).trim().length) })
            : t('editor.review.noDescription')]
        ])
      }
    ];
  });

  protected readonly checks = computed(() => {
    const photos = this.editor.media().length;
    const v = this.editor.value();
    return [
      { key: 'form', ok: this.editor.stepsValid(['basics', 'details', 'location', 'pricing']), required: true },
      { key: 'photos', ok: photos > 0, required: true, params: { count: photos } },
      { key: 'morePhotos', ok: photos >= 5, required: false },
      { key: 'description', ok: !!(v.pricing.descriptionAr.trim() || v.pricing.descriptionEn.trim()), required: false },
      { key: 'map', ok: !!v.location.point, required: false }
    ];
  });
}
