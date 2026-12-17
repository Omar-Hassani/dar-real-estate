import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  {
    path: '',
    ...withScope('home'),
    loadComponent: () => import('./home').then(m => m.Home)
  }
] satisfies Routes;
