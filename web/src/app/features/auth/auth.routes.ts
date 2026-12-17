import { Routes } from '@angular/router';
import { guestGuard } from '../../core/guards/guards';
import { withScope } from '../../core/i18n/scope.resolver';

export default [
  {
    path: '',
    ...withScope('auth'),
    canActivate: [guestGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'login' },
      { path: 'login', loadComponent: () => import('./pages/login/login').then(m => m.Login) },
      { path: 'register', loadComponent: () => import('./pages/register/register').then(m => m.Register) },
      { path: 'forgot-password', loadComponent: () => import('./pages/forgot-password/forgot-password').then(m => m.ForgotPassword) }
    ]
  }
] satisfies Routes;
