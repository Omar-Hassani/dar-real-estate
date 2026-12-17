import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { ListingDetailsDto } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { Icon } from '../../../../shared/ui/icon/icon';

export interface Fact {
  key: string;
  icon: string;
  /** Translation key of the label */
  label: string;
  value: string;
}

/**
 * Two blocks: the property's specifications, and the facts that matter in Syria today
 * (title deed type, hours of state electricity, backup power, water source).
 * Unknown values are skipped instead of showing "N/A" rows.
 */
@Component({
  selector: 're-listing-facts',
  imports: [TranslocoPipe, Icon],
  templateUrl: './listing-facts.html',
  styleUrl: './listing-facts.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ListingFacts {
  private readonly transloco = inject(TranslocoService);
  private readonly currency = inject(CurrencyService);
  private readonly language = inject(LanguageService);

  readonly listing = input.required<ListingDetailsDto>();

  protected readonly specs = computed<Fact[]>(() => {
    this.language.lang();
    const l = this.listing();
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const n = (v: number) => this.currency.number(v);
    const sqm = t('common.sqm');

    const facts: (Fact | null)[] = [
      { key: 'type', icon: l.propertyType.icon ?? 'home', label: 'listing.facts.type', value: l.propertyType.name },
      {
        key: 'offer', icon: 'tag', label: 'listing.facts.offer',
        value: l.rentPeriod ? `${t(`enums.OfferType.${l.offerType}`)} (${t(`enums.RentPeriod.${l.rentPeriod}`)})` : t(`enums.OfferType.${l.offerType}`)
      },
      { key: 'area', icon: 'ruler', label: 'listing.facts.area', value: `${n(l.area)} ${sqm}` },
      l.plotArea ? { key: 'plot', icon: 'land', label: 'listing.facts.plotArea', value: `${n(l.plotArea)} ${sqm}` } : null,
      l.bedrooms != null ? { key: 'bed', icon: 'bed', label: 'listing.facts.bedrooms', value: n(l.bedrooms) } : null,
      l.bathrooms != null ? { key: 'bath', icon: 'bath', label: 'listing.facts.bathrooms', value: n(l.bathrooms) } : null,
      l.livingRooms != null ? { key: 'living', icon: 'sofa', label: 'listing.facts.livingRooms', value: n(l.livingRooms) } : null,
      l.floor != null ? { key: 'floor', icon: 'floor', label: 'listing.facts.floor', value: this.floorText(l.floor, l.totalFloors) } : null,
      l.floor == null && l.totalFloors ? { key: 'floors', icon: 'floor', label: 'listing.facts.totalFloors', value: n(l.totalFloors) } : null,
      l.buildYear ? { key: 'year', icon: 'calendar', label: 'listing.facts.buildYear', value: String(l.buildYear) } : null,
      l.direction?.length
        ? { key: 'dir', icon: 'compass', label: 'listing.facts.direction', value: this.list(l.direction.map(d => t(`enums.Direction.${d}`))) }
        : null,
      l.finishing ? { key: 'finish', icon: 'brush', label: 'listing.facts.finishing', value: t(`enums.FinishingType.${l.finishing}`) } : null,
      l.furnishing ? { key: 'furnish', icon: 'sofa', label: 'listing.facts.furnishing', value: t(`enums.FurnishingStatus.${l.furnishing}`) } : null
    ];
    return facts.filter((f): f is Fact => f !== null);
  });

  protected readonly syrian = computed<Fact[]>(() => {
    this.language.lang();
    const l = this.listing();
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);

    const facts: (Fact | null)[] = [
      l.ownershipType ? { key: 'deed', icon: 'file-check', label: 'listing.facts.ownership', value: l.ownershipType.name } : null,
      l.electricityHours != null
        ? { key: 'power', icon: 'zap', label: 'listing.facts.electricity', value: t('listing.facts.hoursPerDay', { count: this.currency.number(l.electricityHours) }) }
        : null,
      l.powerBackup?.length
        ? { key: 'backup', icon: 'sun', label: 'listing.facts.powerBackup', value: this.list(l.powerBackup.map(p => t(`enums.PowerBackup.${p}`))) }
        : null,
      l.waterSource?.length
        ? { key: 'water', icon: 'droplet', label: 'listing.facts.water', value: this.list(l.waterSource.map(w => t(`enums.WaterSource.${w}`))) }
        : null
    ];
    return facts.filter((f): f is Fact => f !== null);
  });

  /** 0 → ground floor, negative → basement, otherwise "3 of 5". */
  private floorText(floor: number, total: number | null | undefined): string {
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const name = floor === 0 ? t('listing.facts.ground') : floor < 0 ? t('listing.facts.basement') : this.currency.number(floor);
    return total ? t('listing.facts.floorOf', { floor: name, total: this.currency.number(total) }) : name;
  }

  private list(items: string[]): string {
    return items.join(this.language.lang() === 'ar' ? '، ' : ', ');
  }
}
