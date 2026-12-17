import { ApplicationConfig, mergeApplicationConfig } from '@angular/core';
import { provideServerRendering, withRoutes } from '@angular/ssr';
import { appConfig } from './app.config';
import { serverRoutes } from './app.routes.server';

/**
 * Server-only providers.
 * The API base stays relative ("/api/v1") on the server too: Angular resolves it against the incoming request,
 * and server.ts (or the dev-server proxy) forwards /api to the .NET API. Same URLs on both sides means the
 * HTTP transfer cache keys match, so the browser reuses every GET made during SSR instead of repeating it.
 */
const serverConfig: ApplicationConfig = {
  providers: [provideServerRendering(withRoutes(serverRoutes))]
};

export const config = mergeApplicationConfig(appConfig, serverConfig);
