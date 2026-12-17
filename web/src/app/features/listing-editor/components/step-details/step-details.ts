import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { InputNumberModule } from 'primeng/inputnumber';
import {
  DIRECTIONS, DirectionFlag, FINISHING_TYPES, FinishingType, FURNISHING_STATUSES, FurnishingStatus, POWER_BACKUPS,
  PowerBackupFlag, WATER_SOURCES, WaterSourceFlag
} from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { ChoiceChips, ChoiceOption } from '../../../../shared/ui/choice-chips/choice-chips';
import { CountStepper } from '../../../../shared/ui/count-stepper/count-stepper';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { ListingEditorService } from '../../data-access/listing-editor.service';

/**
 * Step 2 — size, rooms, floor, finishing, then what matters in Syria (title deed, hours of state
 * electricity, backup power, water) and the amenities. Fields that don't apply to the chosen
 * property type are hidden (no rooms for land, no floor for a villa...).
 */
@Component({
  selector: 're-step-details',
  imports: [ReactiveFormsModule, TranslocoPipe, InputNumberModule, ChoiceChips, CountStepper, FieldError, Icon],
  templateUrl: './step-details.html',
  styleUrl: './step-details.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class StepDetails {
  protected readonly editor = inject(ListingEditorService);
  protected readonly reference = inject(ReferenceDataService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  protected readonly group = this.editor.form.controls.details;

  protected readonly type = this.editor.propertyType;
  protected readonly showRooms = computed(() => this.type()?.supportsRooms ?? true);
  protected readonly showFloor = computed(() => this.type()?.supportsFloors ?? true);
  /** Houses, villas, land, farms: the plot is part of what is sold. */
  protected readonly showPlot = computed(() => !(this.type()?.supportsFloors ?? true));
  protected readonly residential = computed(() => this.type()?.isResidential ?? true);
  protected readonly selectedAmenities = computed(() => new Set(this.editor.value().details.amenityIds));

  protected readonly floorNames = computed<Record<number, string>>(() => {
    this.language.lang();
    return { 0: this.t('listing.facts.ground'), [-1]: this.t('listing.facts.basement') };
  });

  protected readonly directions = this.options<DirectionFlag>(DIRECTIONS, 'Direction');
  protected readonly finishings = this.options<FinishingType>(FINISHING_TYPES, 'FinishingType');
  protected readonly furnishings = this.options<FurnishingStatus>(FURNISHING_STATUSES, 'FurnishingStatus');
  protected readonly backups = this.options<PowerBackupFlag>(POWER_BACKUPS, 'PowerBackup');
  protected readonly waters = this.options<WaterSourceFlag>(WATER_SOURCES, 'WaterSource');

  protected readonly ownerships = computed<ChoiceOption<number>[]>(() =>
    this.reference.ownershipTypes().map(o => ({ value: o.id, label: o.name })));

  protected toggleAmenity(id: number): void {
    const control = this.group.controls.amenityIds;
    const current = control.value;
    control.setValue(current.includes(id) ? current.filter(x => x !== id) : [...current, id]);
    control.markAsDirty();
  }

  private options<T extends string>(values: readonly T[], enumName: string) {
    return computed<ChoiceOption<T>[]>(() => {
      this.language.lang();
      return values.map(v => ({ value: v, label: this.t(`enums.${enumName}.${v}`) }));
    });
  }

  private t(key: string): string {
    return this.transloco.translate(key);
  }
}
