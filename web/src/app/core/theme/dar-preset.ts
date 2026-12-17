import { definePreset } from '@primeuix/themes';
import Aura from '@primeuix/themes/aura';

/**
 * PrimeNG theme = Aura structure + "دار" identity:
 * primary = مياه العاصي (teal), surfaces = warm stone (light) / basalt (dark).
 * Brand CSS variables in styles.css use the same values, so Tailwind utilities and PrimeNG match.
 */
export const DarPreset = definePreset(Aura, {
  primitive: {
    borderRadius: { none: '0', xs: '4px', sm: '6px', md: '10px', lg: '14px', xl: '18px' }
  },
  semantic: {
    primary: {
      50: '#e8f3f1', 100: '#c8e4df', 200: '#a2d2ca', 300: '#6fbaae', 400: '#34a89a',
      500: '#1a8c7f', 600: '#0e6b63', 700: '#0b5750', 800: '#09463f', 900: '#073630', 950: '#04231f'
    },
    focusRing: { width: '2px', style: 'solid', color: '{primary.color}', offset: '2px' },
    formField: { borderRadius: '10px', paddingY: '0.625rem' },
    colorScheme: {
      light: {
        surface: {
          0: '#ffffff', 50: '#faf8f4', 100: '#f3efe8', 200: '#e6e1d8', 300: '#d3cdc2', 400: '#a9a39a',
          500: '#7b7f80', 600: '#5f676b', 700: '#454c50', 800: '#2c3336', 900: '#1c2124', 950: '#111416'
        },
        primary: { color: '{primary.600}', contrastColor: '#ffffff', hoverColor: '{primary.700}', activeColor: '{primary.800}' },
        highlight: { background: '{primary.50}', focusBackground: '{primary.100}', color: '{primary.700}', focusColor: '{primary.800}' }
      },
      dark: {
        surface: {
          0: '#ffffff', 50: '#eceae5', 100: '#d4d8d9', 200: '#a5adb0', 300: '#7d878b', 400: '#5a6569',
          500: '#3d484c', 600: '#2a3539', 700: '#1e292d', 800: '#172023', 900: '#121a1c', 950: '#0f1517'
        },
        primary: { color: '{primary.400}', contrastColor: '#0f1517', hoverColor: '{primary.300}', activeColor: '{primary.200}' },
        highlight: { background: 'color-mix(in srgb, {primary.400}, transparent 84%)', focusBackground: 'color-mix(in srgb, {primary.400}, transparent 76%)', color: 'rgba(255,255,255,.87)', focusColor: 'rgba(255,255,255,.87)' }
      }
    }
  }
});
