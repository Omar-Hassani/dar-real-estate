import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  {
    path: '',
    ...withScope('search'),
    // Query-param changes are handled by the page itself (no resolver re-run, no component re-creation).
    runGuardsAndResolvers: 'pathParamsChange',
    loadComponent: () => import('./pages/search-page/search-page').then(m => m.SearchPage)
  }
] satisfies Routes;
