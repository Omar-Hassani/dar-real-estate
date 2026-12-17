import { RenderMode, ServerRoute } from '@angular/ssr';

/**
 * Hybrid rendering per route:
 * - Server: public pages (SEO + link previews) rendered per request.
 * - Client: private areas (dashboard, admin, listing editor) — no SEO value, need the browser session.
 * - Static pages (about, terms...) are server-rendered too: they share the header/footer, which read live
 *   data (governorates, rates) that is not available at build time for prerendering.
 * New feature routes are added here as they are implemented.
 */
export const serverRoutes: ServerRoute[] = [
  { path: '', renderMode: RenderMode.Server },
  { path: ':lang', renderMode: RenderMode.Server },
  { path: ':lang/auth/**', renderMode: RenderMode.Server },
  { path: ':lang/search', renderMode: RenderMode.Server },
  { path: ':lang/listings/**', renderMode: RenderMode.Server },
  { path: ':lang/agencies', renderMode: RenderMode.Server },
  { path: ':lang/agencies/**', renderMode: RenderMode.Server },
  { path: ':lang/users/**', renderMode: RenderMode.Server },
  { path: ':lang/about', renderMode: RenderMode.Server },
  { path: ':lang/contact', renderMode: RenderMode.Server },
  { path: ':lang/terms', renderMode: RenderMode.Server },
  { path: ':lang/privacy', renderMode: RenderMode.Server },
  { path: ':lang/add-listing', renderMode: RenderMode.Client },
  { path: ':lang/dashboard', renderMode: RenderMode.Client },
  { path: ':lang/dashboard/**', renderMode: RenderMode.Client },
  { path: ':lang/admin', renderMode: RenderMode.Client },
  { path: ':lang/admin/**', renderMode: RenderMode.Client },
  { path: '**', renderMode: RenderMode.Server }
];
