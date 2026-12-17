import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  {
    path: '',
    ...withScope('profiles'),
    children: [
      {
        path: '',
        pathMatch: 'full',
        // Filters (q, governorateId) are query params handled by the page — no resolver re-run per keystroke.
        runGuardsAndResolvers: 'pathParamsChange',
        loadComponent: () => import('./pages/agencies-directory/agencies-directory').then(m => m.AgenciesDirectory)
      },
      {
        path: ':slug',
        loadComponent: () => import('./pages/agency-page/agency-page').then(m => m.AgencyPage)
      }
    ]
  }
] satisfies Routes;
