import { inject, Injectable } from '@angular/core';
import { PlatformService } from './platform.service';

/**
 * Preferences readable during SSR are stored in cookies (language, theme, currency),
 * so the server renders the right version on the first request (no flash).
 * Everything else uses localStorage (browser only, failures ignored).
 */
@Injectable({ providedIn: 'root' })
export class StorageService {
  private readonly platform = inject(PlatformService);

  getCookie(name: string): string | null {
    const source = this.platform.isBrowser ? this.platform.document.cookie : this.platform.requestHeader('cookie') ?? '';
    for (const part of source.split(';')) {
      const [key, ...rest] = part.trim().split('=');
      if (key === name) return decodeURIComponent(rest.join('='));
    }
    return null;
  }

  setCookie(name: string, value: string, days = 365): void {
    if (!this.platform.isBrowser) return;
    const expires = new Date(Date.now() + days * 864e5).toUTCString();
    this.platform.document.cookie =
      `${name}=${encodeURIComponent(value)}; expires=${expires}; path=/; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
  }

  get(key: string): string | null {
    if (!this.platform.isBrowser) return null;
    try { return localStorage.getItem(key); } catch { return null; }
  }

  set(key: string, value: string): void {
    if (!this.platform.isBrowser) return;
    try { localStorage.setItem(key, value); } catch { /* private mode / quota */ }
  }

  remove(key: string): void {
    if (!this.platform.isBrowser) return;
    try { localStorage.removeItem(key); } catch { /* ignore */ }
  }

  getJson<T>(key: string): T | null {
    const raw = this.get(key);
    if (!raw) return null;
    try { return JSON.parse(raw) as T; } catch { return null; }
  }

  setJson(key: string, value: unknown): void {
    this.set(key, JSON.stringify(value));
  }
}
