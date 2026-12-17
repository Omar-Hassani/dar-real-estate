import { computed, inject, Injectable, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';
import { catchError, of, shareReplay } from 'rxjs';
import { ApiService } from '../api/api.service';
import { CurrentRatesDto, PriceDto } from '../api/models';
import { LanguageService } from '../i18n/language.service';
import { StorageService } from './storage.service';

export type DisplayCurrency = 'USD' | 'SYP';
const COOKIE = 'currency';

export interface FormattedPrice {
  /** In the user's chosen currency, e.g. "85,000 $" */
  primary: string;
  /** The other currency, e.g. "≈ 12,728,750 ل.س" (null when not computable) */
  secondary: string | null;
}

/**
 * Shows prices in USD or new SYP according to the user's choice, using the live parallel-market rate
 * from GET /exchange-rates/current. Formatting uses Latin digits in both languages.
 */
@Injectable({ providedIn: 'root' })
export class CurrencyService {
  private readonly api = inject(ApiService);
  private readonly storage = inject(StorageService);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);

  readonly currency = signal<DisplayCurrency>(this.storage.getCookie(COOKIE) === 'SYP' ? 'SYP' : 'USD');

  private readonly rates$ = this.api
    .get<CurrentRatesDto>('exchange-rates/current', undefined, { skipLoading: true, silent: true })
    .pipe(catchError(() => of(null)), shareReplay({ bufferSize: 1, refCount: false }));

  readonly rates = toSignal(this.rates$, { initialValue: null });
  /** New SYP per 1 USD (parallel market). */
  readonly usdToSyp = computed(() => this.rates()?.parallel?.mid ?? null);

  set(currency: DisplayCurrency): void {
    this.currency.set(currency);
    this.storage.setCookie(COOKIE, currency);
  }

  toggle(): void {
    this.set(this.currency() === 'USD' ? 'SYP' : 'USD');
  }

  format(price: PriceDto | null | undefined): FormattedPrice | null {
    if (!price) return null;
    const usd = price.amountUsd;
    const syp = price.amountSyp ?? (this.usdToSyp() ? Math.round(usd * this.usdToSyp()!) : null);

    if (this.currency() === 'SYP' && syp !== null) {
      return { primary: this.money(syp, 'SYP'), secondary: this.approx(this.money(usd, 'USD')) };
    }
    return { primary: this.money(usd, 'USD'), secondary: syp !== null ? this.approx(this.money(syp, 'SYP')) : null };
  }

  /** "85,000 $" / "12,728,750 ل.س" — symbol after the number in both languages (local convention). */
  money(amount: number, currency: DisplayCurrency): string {
    const digits = currency === 'USD' && amount < 1000 && amount % 1 !== 0 ? 2 : 0;
    const value = new Intl.NumberFormat(this.language.locale(), { maximumFractionDigits: digits, minimumFractionDigits: 0 }).format(amount);
    const symbol = this.transloco.translate(currency === 'USD' ? 'currency.symbolUSD' : 'currency.symbolSYP');
    return currency === 'USD' && this.language.lang() === 'en' ? `${symbol}${value}` : `${value} ${symbol}`;
  }

  /**
   * Short label for map markers in the chosen currency: "85K $", "12.7M ل.س".
   * Always Latin compact notation (K / M): Arabic words ("ألف") would not fit on a marker.
   */
  compact(amount: number, amountCurrency: string, amountUsd: number): string {
    const rate = this.usdToSyp();
    const useSyp = this.currency() === 'SYP' && (amountCurrency === 'SYP' || rate !== null);
    const value = useSyp ? (amountCurrency === 'SYP' ? amount : amountUsd * rate!) : amountUsd;
    const text = new Intl.NumberFormat('en', { notation: 'compact', maximumFractionDigits: 1 }).format(value);
    return `${text} ${this.transloco.translate(useSyp ? 'currency.symbolSYP' : 'currency.symbolUSD')}`;
  }

  number(value: number, fractionDigits = 0): string {
    return new Intl.NumberFormat(this.language.locale(), { maximumFractionDigits: fractionDigits }).format(value);
  }

  private approx(value: string): string {
    return this.transloco.translate('currency.approx', { value });
  }
}
