import { isPlatformBrowser } from '@angular/common';
import { DOCUMENT, inject, Injectable, PLATFORM_ID, REQUEST } from '@angular/core';

/** SSR-safe access to browser-only APIs and to the incoming request (server). */
@Injectable({ providedIn: 'root' })
export class PlatformService {
  readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));
  readonly isServer = !this.isBrowser;
  readonly document = inject(DOCUMENT);
  /** The Fetch API Request being rendered (server only). */
  private readonly request = inject(REQUEST, { optional: true });

  get window(): (Window & typeof globalThis) | null {
    return this.isBrowser ? window : null;
  }

  /** Header of the request being server-rendered (null in the browser). */
  requestHeader(name: string): string | null {
    return this.request?.headers.get(name) ?? null;
  }
}
