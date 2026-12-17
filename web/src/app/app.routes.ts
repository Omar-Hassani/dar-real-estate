import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { langActivateGuard, langMatchGuard } from './core/guards/guards';
import { EDITOR_ROUTES } from './features/listing-editor/listing-editor.routes';
import { PAGE_ROUTES } from './features/pages/pages.routes';
import { LanguageService } from './core/i18n/language.service';

/**
 * Every page lives under /:lang (ar | en). Features are lazy-loaded.
 * "/" redirects to the preferred language (cookie → browser language → Arabic).
 */
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: () => `/${inject(LanguageService).preferred()}` },
  {
    path: ':lang',
    canMatch: [langMatchGuard],
    canActivate: [langActivateGuard],
    loadComponent: () => import('./layout/shell/shell').then(m => m.Shell),
    children: [
      { path: '', pathMatch: 'full', loadChildren: () => import('./features/home/home.routes') },
      { path: 'auth', loadChildren: () => import('./features/auth/auth.routes') },
      { path: 'search', loadChildren: () => import('./features/search/search.routes') },
      { path: 'listings', loadChildren: () => import('./features/listings/listings.routes') },
      { path: 'agencies', loadChildren: () => import('./features/profiles/agencies.routes') },
      { path: 'users', loadChildren: () => import('./features/profiles/users.routes') },
      ...EDITOR_ROUTES,
      { path: 'dashboard', loadChildren: () => import('./features/dashboard/dashboard.routes') },
      { path: 'admin', loadChildren: () => import('./features/admin/admin.routes') },
      ...PAGE_ROUTES,
      { path: '**', loadComponent: () => import('./features/pages/not-found/not-found').then(m => m.NotFound) }
    ]
  },
  // Old / external links without a language: "/search" → "/ar/search"
  { path: '**', redirectTo: route => `/${inject(LanguageService).preferred()}/${route.url.map(s => s.path).join('/')}` }
];
