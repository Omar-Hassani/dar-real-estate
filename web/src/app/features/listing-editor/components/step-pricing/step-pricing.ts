import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { InputNumberModule } from 'primeng/inputnumber';
import { InputTextModule } from 'primeng/inputtext';
import { TextareaModule } from 'primeng/textarea';
import { ToggleSwitchModule } from 'primeng/toggleswitch';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of, switchMap } from 'rxjs';
import { CityDto, NeighborhoodDto } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { ChoiceChips, ChoiceOption } from '../../../../shared/ui/choice-chips/choice-chips';
import { CountStepper } from '../../../../shared/ui/count-stepper/count-stepper';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingEditorService } from '../../data-access/listing-editor.service';

type TextLang = 'ar' | 'en';

/**
 * Step 4 — price (USD or new SYP, with the live conversion), negotiable, advance payment for rent,
 * title and description in Arabic and/or English, virtual tour link.
 */
@Component({
  selector: 're-step-pricing',
  imports: [
    ReactiveFormsModule, TranslocoPipe, InputNumberModule, InputTextModule, TextareaModule, ToggleSwitchModule,
    ChoiceChips, CountStepper, FieldError, Icon
  ],
  templateUrl: './step-pricing.html',
  styleUrl: './step-pricing.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepPricing {
  protected readonly editor = inject(ListingEditorService);
  private readonly reference = inject(ReferenceDataService);
  private readonly currency = inject(CurrencyService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  protected readonly group = this.editor.form.controls.pricing;
  protected readonly maxTitle = 200;
  protected readonly maxDescription = 4000;
  protected readonly textLangs: TextLang[] = ['ar', 'en'];

  /** Texts start in the interface language; the other one is optional. */
  protected readonly textLang = signal<TextLang>(this.language.lang());

  protected readonly currencies = computed<ChoiceOption<number>[]>(() => {
    this.language.lang();
    return (this.reference.lookups()?.currencies ?? []).map(c => ({
      value: c.id,
      label: this.transloco.translate(c.code === 'USD' ? 'editor.pricing.usd' : 'editor.pricing.syp'),
      hint: c.symbol
    }));
  });

  private readonly currencyCode = computed(() =>
    this.reference.lookups()?.currencies.find(c => c.id === this.editor.value().pricing.currencyId)?.code ?? 'USD');

  /** "≈ 12,728,750 ل.س" under a USD price (or the USD value under a SYP price), at today's parallel rate. */
  protected readonly conversion = computed(() => {
    const price = this.editor.value().pricing.price;
    const rate = this.currency.usdToSyp();
    if (!price || !rate) return null;
    return this.currencyCode() === 'USD'
      ? this.transloco.translate('currency.approx', { value: this.currency.money(Math.round(price * rate), 'SYP') })
      : this.transloco.translate('currency.approx', { value: this.currency.money(price / rate, 'USD') });
  });

  protected readonly rateText = computed(() => {
    const rate = this.currency.usdToSyp();
    return rate ? this.currency.number(rate, 2) : null;
  });

  // Names for the suggested title
  private readonly place = computed(() => this.editor.value().location.place);
  private readonly cities = toSignal(
    toObservable(computed(() => this.place().governorateId)).pipe(switchMap(id => (id ? this.reference.cities(id) : of([] as CityDto[])))),
    { initialValue: [] as CityDto[] });
  private readonly neighborhoods = toSignal(
    toObservable(computed(() => this.place().cityId)).pipe(switchMap(id => (id ? this.reference.neighborhoods(id) : of([] as NeighborhoodDto[])))),
    { initialValue: [] as NeighborhoodDto[] });

  /** "شقة للإيجار في المزة، دمشق" built from the earlier steps (current interface language only). */
  protected readonly suggestedTitle = computed(() => {
    const v = this.editor.value();
    const type = this.editor.propertyType();
    if (!type || !v.basics.offerType) return null;
    const city = this.cities().find(c => c.id === v.location.place.cityId)?.name;
    const hood = this.neighborhoods().find(n => n.id === v.location.place.neighborhoodId)?.name;
    const sep = this.language.lang() === 'ar' ? '، ' : ', ';
    const where = [hood, city].filter(Boolean).join(sep);
    const what = this.transloco.translate(`listing.fallbackTitle.${v.basics.offerType}`, { type: type.name });
    return where ? this.transloco.translate('editor.pricing.titlePattern', { what, where }) : what;
  });

  protected readonly titleControl = computed(() => (this.textLang() === 'ar' ? this.group.controls.titleAr : this.group.controls.titleEn));
  protected readonly descriptionControl = computed(() =>
    this.textLang() === 'ar' ? this.group.controls.descriptionAr : this.group.controls.descriptionEn);

  protected readonly filled = computed(() => {
    const p = this.editor.value().pricing;
    return { ar: !!(p.titleAr.trim() || p.descriptionAr.trim()), en: !!(p.titleEn.trim() || p.descriptionEn.trim()) };
  });

  protected useSuggestion(): void {
    const title = this.suggestedTitle();
    if (!title) return;
    this.textLang.set(this.language.lang());
    const control = this.titleControl();
    control.setValue(title.slice(0, this.maxTitle));
    control.markAsDirty();
  }
}
