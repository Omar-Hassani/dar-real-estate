import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

/** Static content pages, mounted under /:lang (server-rendered for SEO; their content lives in i18n/pages/*.json). */
export const PAGE_ROUTES: Routes = [
  { path: 'about', ...withScope('pages'), loadComponent: () => import('./about/about').then(m => m.About) },
  { path: 'contact', ...withScope('pages'), loadComponent: () => import('./contact/contact').then(m => m.Contact) },
  { path: 'terms', ...withScope('pages'), loadComponent: () => import('./terms/terms').then(m => m.Terms) },
  { path: 'privacy', ...withScope('pages'), loadComponent: () => import('./privacy/privacy').then(m => m.Privacy) }
];
