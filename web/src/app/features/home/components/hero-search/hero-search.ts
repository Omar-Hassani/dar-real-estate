import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputNumberModule } from 'primeng/inputnumber';
import { SelectModule } from 'primeng/select';
import { OfferType } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { ReferenceDataService } from '../../../../core/reference-data/reference-data.service';
import { CurrencyService } from '../../../../core/services/currency.service';
import { filtersToParams } from '../../../../shared/models/search-filters';
import { LocalizePipe } from '../../../../shared/pipes/localize.pipe';
import { Icon } from '../../../../shared/ui/icon/icon';

/** Quick search: offer (buy / rent), governorate, property type, max price → /search with query params. */
@Component({
  selector: 're-hero-search',
  imports: [FormsModule, RouterLink, TranslocoPipe, LocalizePipe, SelectModule, InputNumberModule, ButtonModule, Icon],
  templateUrl: './hero-search.html',
  styleUrl: './hero-search.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class HeroSearch {
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  protected readonly reference = inject(ReferenceDataService);
  protected readonly currency = inject(CurrencyService);

  readonly totalCount = input<number | null>(null);

  protected readonly offerType = signal<OfferType>('Sale');
  protected readonly governorateId = signal<number | null>(null);
  protected readonly propertyTypeId = signal<number | null>(null);
  protected readonly maxPrice = signal<number | null>(null);

  protected search(): void {
    const params = filtersToParams({
      offerType: this.offerType(),
      governorateId: this.governorateId(),
      propertyTypeIds: this.propertyTypeId() ? [this.propertyTypeId()!] : [],
      maxPrice: this.maxPrice(),
      currency: this.currency.currency()
    });
    void this.router.navigate(this.language.link('search'), { queryParams: params });
  }
}
