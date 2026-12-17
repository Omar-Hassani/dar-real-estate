import { inject, Injectable } from '@angular/core';
import { Meta, Title } from '@angular/platform-browser';
import { TranslocoService } from '@jsverse/transloco';
import { environment } from '../../../environments/environment';
import { Router } from '@angular/router';
import { LanguageService, LANGS } from '../i18n/language.service';
import { PlatformService } from './platform.service';

export interface SeoData {
  /** Already-translated page title (without the site suffix). Omit for the home page. */
  title?: string;
  description?: string;
  /** Absolute or site-relative image URL for Open Graph / WhatsApp previews. */
  image?: string | null;
  type?: 'website' | 'article' | 'product';
  /** Path WITHOUT the language prefix, e.g. "/listings/100245-shqa". Defaults to the current route. */
  path?: string;
  noIndex?: boolean;
  /** schema.org JSON-LD object (e.g. RealEstateListing). */
  jsonLd?: Record<string, unknown> | null;
}

/**
 * Title, description, Open Graph / Twitter, canonical + hreflang alternates and JSON-LD.
 * Works during SSR (writes into the server-rendered <head>), which is what crawlers and WhatsApp/Facebook previews read.
 */
@Injectable({ providedIn: 'root' })
export class SeoService {
  private readonly title = inject(Title);
  private readonly meta = inject(Meta);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly platform = inject(PlatformService);
  private readonly router = inject(Router);

  set(data: SeoData): void {
    const t = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const lang = this.language.lang();
    const fullTitle = data.title ? t('seo.titleTemplate', { title: data.title }) : t('seo.defaultTitle');
    const description = (data.description ?? t('app.description')).slice(0, 300);
    const path = data.path ?? this.currentPathWithoutLang();
    const url = `${environment.siteUrl}/${lang}${path === '/' ? '' : path}`;
    const image = this.absolute(data.image ?? '/og-default.jpg');

    this.title.setTitle(fullTitle);
    this.tag('name', 'description', description);
    this.tag('name', 'robots', data.noIndex ? 'noindex, nofollow' : 'index, follow');

    this.tag('property', 'og:site_name', t('app.name'));
    this.tag('property', 'og:type', data.type ?? 'website');
    this.tag('property', 'og:title', fullTitle);
    this.tag('property', 'og:description', description);
    this.tag('property', 'og:url', url);
    this.tag('property', 'og:image', image);
    this.tag('property', 'og:locale', lang === 'ar' ? 'ar_SY' : 'en_US');
    this.tag('name', 'twitter:card', 'summary_large_image');
    this.tag('name', 'twitter:title', fullTitle);
    this.tag('name', 'twitter:description', description);
    this.tag('name', 'twitter:image', image);

    this.setLinks(path, url);
    this.setJsonLd(data.jsonLd ?? null);
  }

  private setLinks(path: string, canonical: string): void {
    const head = this.platform.document.head;
    head.querySelectorAll('link[rel="canonical"], link[rel="alternate"][hreflang]').forEach(el => el.remove());

    this.link({ rel: 'canonical', href: canonical });
    for (const lang of LANGS)
      this.link({ rel: 'alternate', hreflang: lang, href: `${environment.siteUrl}/${lang}${path === '/' ? '' : path}` });
    this.link({ rel: 'alternate', hreflang: 'x-default', href: `${environment.siteUrl}/ar${path === '/' ? '' : path}` });
  }

  private setJsonLd(data: Record<string, unknown> | null): void {
    const doc = this.platform.document;
    doc.head.querySelector('script[data-seo="jsonld"]')?.remove();
    if (!data) return;
    const script = doc.createElement('script');
    script.type = 'application/ld+json';
    script.setAttribute('data-seo', 'jsonld');
    script.textContent = JSON.stringify(data).replace(/</g, '\\u003c');
    doc.head.appendChild(script);
  }

  private link(attrs: Record<string, string>): void {
    const el = this.platform.document.createElement('link');
    for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
    this.platform.document.head.appendChild(el);
  }

  private tag(attr: 'name' | 'property', key: string, content: string): void {
    this.meta.updateTag({ [attr]: key, content } as never, `${attr}="${key}"`);
  }

  private currentPathWithoutLang(): string {
    const path = this.router.url.split(/[?#]/)[0];
    return path.replace(/^\/(ar|en)(?=\/|$)/, '') || '/';
  }

  private absolute(url: string): string {
    return /^https?:\/\//.test(url) ? url : `${environment.siteUrl}${url.startsWith('/') ? '' : '/'}${url}`;
  }
}
