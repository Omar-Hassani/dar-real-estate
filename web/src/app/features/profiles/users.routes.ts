import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  {
    path: ':id',
    ...withScope('profiles'),
    loadComponent: () => import('./pages/advertiser-page/advertiser-page').then(m => m.AdvertiserPage)
  }
] satisfies Routes;
