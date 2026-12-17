import { Routes } from '@angular/router';
import { roleGuard } from '../../core/guards/guards';
import { withScope } from '../../core/i18n/scope.resolver';

/** Admin / moderator area (client-rendered). Users, rates and the audit log are admin-only (as in the API). */
export default [
  {
    path: '',
    canActivate: [roleGuard('Admin', 'Moderator')],
    ...withScope('admin'),
    loadComponent: () => import('./layout/admin-layout/admin-layout').then(m => m.AdminLayout),
    children: [
      { path: '', pathMatch: 'full', loadComponent: () => import('./pages/overview/admin-overview').then(m => m.AdminOverview) },
      { path: 'moderation', loadComponent: () => import('./pages/moderation-queue/moderation-queue').then(m => m.ModerationQueue) },
      {
        path: 'moderation/:id',
        // The review reuses the listing page components (facts, amenities, map) and their labels.
        ...withScope('listing'),
        loadComponent: () => import('./pages/moderation-review/moderation-review').then(m => m.ModerationReview)
      },
      { path: 'reports', loadComponent: () => import('./pages/reports/admin-reports').then(m => m.AdminReports) },
      { path: 'agencies', loadComponent: () => import('./pages/agencies/admin-agencies').then(m => m.AdminAgencies) },
      {
        path: 'users',
        canActivate: [roleGuard('Admin')],
        runGuardsAndResolvers: 'pathParamsChange',
        loadComponent: () => import('./pages/users/admin-users').then(m => m.AdminUsers)
      },
      { path: 'exchange-rates', canActivate: [roleGuard('Admin')], loadComponent: () => import('./pages/exchange-rates/admin-rates').then(m => m.AdminRates) },
      { path: 'audit', canActivate: [roleGuard('Admin')], loadComponent: () => import('./pages/audit-log/audit-log').then(m => m.AuditLog) }
    ]
  }
] satisfies Routes;
