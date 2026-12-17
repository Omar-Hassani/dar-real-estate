import { computed, effect, inject, Injectable, signal } from '@angular/core';
import { PlatformService } from './platform.service';
import { StorageService } from './storage.service';

export type ThemeMode = 'light' | 'dark' | 'system';
const COOKIE = 'theme';

/**
 * Light / dark / system. The choice is a cookie so SSR renders the right class on <html> (no white flash).
 * "system" follows prefers-color-scheme in the browser (rendered light on the server).
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly platform = inject(PlatformService);
  private readonly storage = inject(StorageService);

  readonly mode = signal<ThemeMode>(this.readCookie());
  private readonly systemDark = signal(false);
  readonly isDark = computed(() => this.mode() === 'dark' || (this.mode() === 'system' && this.systemDark()));

  constructor() {
    const win = this.platform.window;
    if (win?.matchMedia) {
      const media = win.matchMedia('(prefers-color-scheme: dark)');
      this.systemDark.set(media.matches);
      media.addEventListener('change', e => this.systemDark.set(e.matches));
    }

    effect(() => {
      const html = this.platform.document.documentElement;
      html.classList.toggle('app-dark', this.isDark());
      html.style.colorScheme = this.isDark() ? 'dark' : 'light';
    });
  }

  set(mode: ThemeMode): void {
    this.mode.set(mode);
    this.storage.setCookie(COOKIE, mode);
  }

  toggle(): void {
    this.set(this.isDark() ? 'light' : 'dark');
  }

  private readCookie(): ThemeMode {
    const value = this.storage.getCookie(COOKIE);
    return value === 'light' || value === 'dark' ? value : 'system';
  }
}
