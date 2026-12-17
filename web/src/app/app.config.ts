import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, isDevMode, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideClientHydration, withEventReplay, withHttpTransferCacheOptions } from '@angular/platform-browser';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling, withRouterConfig } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';
import { provideTransloco } from '@jsverse/transloco';
import { ConfirmationService, MessageService } from 'primeng/api';
import { providePrimeNG } from 'primeng/config';
import { routes } from './app.routes';
import { AuthService } from './core/auth/auth.service';
import { TranslocoBundleLoader } from './core/i18n/transloco-loader';
import { authInterceptor, errorInterceptor, languageInterceptor, loadingInterceptor } from './core/interceptors/interceptors';
import { LeafletMapProvider } from './core/maps/leaflet-map.provider';
import { MAP_PROVIDER } from './core/maps/map-provider';
import { DarPreset } from './core/theme/dar-preset';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withInMemoryScrolling({ scrollPositionRestoration: 'enabled', anchorScrolling: 'enabled' }),
      withRouterConfig({ paramsInheritanceStrategy: 'always' })
    ),
    // Interceptor order (outer → inner): loading, error toast, language header, auth (token + refresh on 401).
    provideHttpClient(withFetch(), withInterceptors([loadingInterceptor, errorInterceptor, languageInterceptor, authInterceptor])),
    // SSR → browser: reuse GET responses fetched on the server (no double requests on hydration).
    provideClientHydration(withEventReplay(), withHttpTransferCacheOptions({ includePostRequests: false })),
    provideTransloco({
      config: {
        availableLangs: ['ar', 'en'],
        defaultLang: 'ar',
        fallbackLang: 'ar',
        reRenderOnLangChange: true,
        prodMode: !isDevMode(),
        missingHandler: { useFallbackTranslation: true, logMissingKey: isDevMode() }
      },
      loader: TranslocoBundleLoader
    }),
    providePrimeNG({
      ripple: false,
      theme: {
        preset: DarPreset,
        options: {
          darkModeSelector: '.app-dark',
          cssLayer: { name: 'primeng', order: 'theme, base, primeng, components, utilities' }
        }
      }
    }),
    MessageService,
    ConfirmationService,
    { provide: MAP_PROVIDER, useExisting: LeafletMapProvider },
    provideAppInitializer(() => inject(AuthService).init()),
    provideServiceWorker('ngsw-worker.js', {
      enabled: !isDevMode(),
      registrationStrategy: 'registerWhenStable:30000'
    })
  ]
};
