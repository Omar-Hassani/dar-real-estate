import { Routes } from '@angular/router';
import { authGuard } from '../../core/guards/guards';
import { withScope } from '../../core/i18n/scope.resolver';

/**
 * Signed-in area (client-rendered). The listing editor lives at dashboard/listings/:id/edit
 * (see listing-editor.routes.ts, matched before these routes).
 */
export default [
  {
    path: '',
    canActivate: [authGuard],
    ...withScope('dashboard'),
    loadComponent: () => import('./layout/dashboard-layout/dashboard-layout').then(m => m.DashboardLayout),
    children: [
      { path: '', pathMatch: 'full', loadComponent: () => import('./pages/overview/overview').then(m => m.Overview) },
      {
        path: 'listings',
        // ?status= tabs are handled by the page
        runGuardsAndResolvers: 'pathParamsChange',
        loadComponent: () => import('./pages/my-listings/my-listings').then(m => m.MyListings)
      },
      { path: 'favorites', loadComponent: () => import('./pages/favorites/favorites').then(m => m.Favorites) },
      { path: 'saved-searches', loadComponent: () => import('./pages/saved-searches/saved-searches').then(m => m.SavedSearches) },
      { path: 'profile', loadComponent: () => import('./pages/profile/profile').then(m => m.Profile) },
      { path: 'messages', loadChildren: () => import('../messages/messages.routes') },
      { path: 'notifications', loadComponent: () => import('../notifications/pages/notifications-page/notifications-page').then(m => m.NotificationsPage) },
      {
        path: 'notifications/settings',
        loadComponent: () => import('../notifications/pages/notification-settings/notification-settings').then(m => m.NotificationSettings)
      },
      { path: 'agency', loadComponent: () => import('./pages/agency/agency').then(m => m.Agency) }
    ]
  }
] satisfies Routes;
