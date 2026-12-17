import { Routes } from '@angular/router';
import { authGuard } from '../../core/guards/guards';
import { withScope } from '../../core/i18n/scope.resolver';

const loadEditor = () => import('./pages/listing-editor/listing-editor').then(m => m.ListingEditor);

/**
 * Listing editor routes, mounted under /:lang (client-rendered: private, needs the session).
 * The editor reuses the listing page labels (facts, enums), so both scopes are loaded.
 */
export const EDITOR_ROUTES: Routes = [
  {
    path: 'add-listing',
    canActivate: [authGuard],
    ...withScope('editor', 'listing'),
    loadComponent: loadEditor
  },
  {
    path: 'dashboard/listings/:id/edit',
    canActivate: [authGuard],
    ...withScope('editor', 'listing'),
    // ?step= changes are handled by the page.
    runGuardsAndResolvers: 'pathParamsChange',
    loadComponent: loadEditor
  }
];
