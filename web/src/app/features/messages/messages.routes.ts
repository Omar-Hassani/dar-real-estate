import { Routes } from '@angular/router';
import { withScope } from '../../core/i18n/scope.resolver';

/**
 * /dashboard/messages            → inbox (+ "select a conversation" on wide screens)
 * /dashboard/messages/:id        → inbox + thread (phones show only the thread)
 * The page component stays mounted while switching conversations, so the ChatHub connection is not re-created.
 */
export default [
  {
    path: '',
    ...withScope('messages'),
    loadComponent: () => import('./pages/messages-page/messages-page').then(m => m.MessagesPage),
    children: [
      { path: '', loadComponent: () => import('./pages/no-conversation/no-conversation').then(m => m.NoConversation) },
      { path: ':id', loadComponent: () => import('./pages/thread/thread').then(m => m.Thread) }
    ]
  }
] satisfies Routes;
