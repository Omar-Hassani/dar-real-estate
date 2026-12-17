import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { LanguageService } from '../../core/i18n/language.service';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  // /listings alone has no page of its own: the search is the list.
  { path: '', pathMatch: 'full', redirectTo: () => `/${inject(LanguageService).lang()}/search` },
  {
    // "{referenceNumber}-{slug}" — the page reacts to slug changes itself (similar listings → same component).
    path: ':slug',
    ...withScope('listing'),
    loadComponent: () => import('./pages/listing-details/listing-details').then(m => m.ListingDetails)
  }
] satisfies Routes;
