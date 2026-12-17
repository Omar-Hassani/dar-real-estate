import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { OFFER_TYPES, OfferType, RENT_PERIODS, RentPeriod } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { ChoiceChips, ChoiceOption } from '../../../../shared/ui/choice-chips/choice-chips';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { ListingEditorService } from '../../data-access/listing-editor.service';

/** Step 1 — sale or rent, rent period, and the property type. */
@Component({
  selector: 're-step-basics',
  imports: [ReactiveFormsModule, TranslocoPipe, ChoiceChips, FieldError],
  templateUrl: './step-basics.html',
  styleUrl: './step-basics.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepBasics {
  protected readonly editor = inject(ListingEditorService);
  private readonly reference = inject(ReferenceDataService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  protected readonly group = this.editor.form.controls.basics;

  protected readonly offers = computed<ChoiceOption<OfferType>[]>(() => {
    this.language.lang();
    return OFFER_TYPES.map(o => ({
      value: o,
      label: this.transloco.translate(`enums.OfferType.${o}`),
      icon: o === 'Sale' ? 'key' : 'calendar'
    }));
  });

  protected readonly periods = computed<ChoiceOption<RentPeriod>[]>(() => {
    this.language.lang();
    return RENT_PERIODS.map(p => ({ value: p, label: this.transloco.translate(`enums.RentPeriod.${p}`) }));
  });

  protected readonly types = computed<ChoiceOption<number>[]>(() =>
    this.reference.propertyTypes().map(t => ({ value: t.id, label: t.name, icon: t.slug })));
}
