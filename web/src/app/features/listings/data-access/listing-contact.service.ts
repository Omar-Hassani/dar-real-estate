import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { finalize, Observable, of, tap } from 'rxjs';
import { ApiService } from '../../../core/api/api.service';
import { ContactInfoDto, ListingDetailsDto } from '../../../core/api/models';
import { AuthService } from '../../../core/auth/auth.service';
import { ChatService } from '../../../core/chat/chat.service';
import { LanguageService } from '../../../core/i18n/language.service';
import { NotifyService } from '../../../core/services/notify.service';
import { PlatformService } from '../../../core/services/platform.service';

export type ContactChannel = 'Phone' | 'WhatsApp';

/**
 * Advertiser contact for one listing page (provided by the page; shared by the side panel and the
 * mobile contact bar). The number is revealed by the API for signed-in users only — each reveal is
 * counted as a contact for the advertiser's statistics and is rate-limited against scraping.
 */
@Injectable()
export class ListingContactService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly platform = inject(PlatformService);

  readonly contact = signal<ContactInfoDto | null>(null);
  readonly loading = signal<ContactChannel | null>(null);
  /** "Message" button: the conversation is being opened. */
  readonly starting = signal(false);

  private readonly chat = inject(ChatService);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);

  private listingId: string | null = null;

  /** Call this when the page shows a (different) listing. */
  setListing(id: string): void {
    if (this.listingId === id) return;
    this.listingId = id;
    this.contact.set(null);
  }

  /** Shows the number; on phones also opens the dialer. */
  call(): void {
    if (!this.canReveal()) return;
    this.reveal('Phone').subscribe(info => {
      if (info.phoneNumber && this.isTouch()) this.platform.window!.location.href = `tel:${info.phoneNumber}`;
    });
  }

  /** Opens a WhatsApp chat with a ready message that includes the listing link. */
  whatsApp(listing: ListingDetailsDto): void {
    if (!this.canReveal()) return;
    const win = this.platform.window!;

    const cached = this.contact();
    if (cached) {
      const url = this.whatsAppUrl(cached, listing);
      if (url) win.open(url, '_blank', 'noopener');
      return;
    }

    // Opened inside the click (so it is not blocked as a pop-up); its address is set once the API answers.
    const tab = win.open('', '_blank');
    this.reveal('WhatsApp').subscribe({
      next: info => {
        const url = this.whatsAppUrl(info, listing);
        if (!url) { tab?.close(); return; }
        if (tab) { tab.opener = null; tab.location.href = url; }
        else win.location.href = url;
      },
      error: () => tab?.close()
    });
  }

  /** Opens (or creates) the in-app conversation with the advertiser about this listing. */
  openChat(listing: ListingDetailsDto): void {
    if (!this.auth.requireLogin() || this.starting()) return;
    this.starting.set(true);
    this.chat.start(listing.id).pipe(finalize(() => this.starting.set(false))).subscribe({
      next: conversation => void this.router.navigate(this.language.link(['dashboard', 'messages', conversation.id])),
      error: (error: HttpErrorResponse) => {
        // Starting a conversation needs a verified phone (same rule as revealing the number).
        if (error.status === 403) this.notify.warn('listing.contact.phoneRequired');
        else this.notify.error((error.error as { message?: string } | null)?.message ?? 'errors.unknown');
      }
    });
  }

  /** Signed in (otherwise → login and back), a listing is set, and no reveal is already running. */
  private canReveal(): boolean {
    return this.auth.requireLogin() && this.listingId !== null && this.loading() === null && this.platform.isBrowser;
  }

  private reveal(channel: ContactChannel): Observable<ContactInfoDto> {
    const cached = this.contact();
    if (cached) return of(cached);

    this.loading.set(channel);
    return this.api.post<ContactInfoDto>(`listings/${this.listingId}/contact`, { channel }, { skipLoading: true }).pipe(
      tap(info => this.contact.set(info)),
      finalize(() => this.loading.set(null)));
  }

  private whatsAppUrl(info: ContactInfoDto, listing: ListingDetailsDto): string | null {
    const number = (info.whatsAppNumber ?? info.phoneNumber ?? '').replace(/\D/g, '');
    return number ? `https://wa.me/${number}?text=${encodeURIComponent(this.message(listing))}` : null;
  }

  private message(listing: ListingDetailsDto): string {
    const origin = this.platform.window?.location.origin ?? '';
    const url = `${origin}/${this.language.lang()}/listings/${listing.referenceNumber}-${listing.slug}`;
    return this.transloco.translate('listing.contact.whatsAppMessage', {
      title: listing.title ?? listing.propertyType.name,
      ref: listing.referenceNumber,
      url
    });
  }

  private isTouch(): boolean {
    return this.platform.window?.matchMedia('(pointer: coarse)').matches ?? false;
  }
}
