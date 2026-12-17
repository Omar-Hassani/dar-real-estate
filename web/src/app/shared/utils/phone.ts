import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

/**
 * Same rules as the backend PhoneNumber value object:
 * Syrian mobiles (0933 123 456, 933123456, 00963..., +963...) and international numbers (Syrians abroad).
 * Arabic-Indic digits are accepted. Returns E.164 or null.
 */
export function normalizePhone(input: string | null | undefined): string | null {
  if (!input) return null;
  let s = '';
  for (const ch of input.trim()) {
    const code = ch.charCodeAt(0);
    if (code >= 0x0660 && code <= 0x0669) s += String(code - 0x0660);          // ٠-٩
    else if (code >= 0x06f0 && code <= 0x06f9) s += String(code - 0x06f0);     // ۰-۹
    else if (/\d/.test(ch) || (ch === '+' && s.length === 0)) s += ch;
    else if (' -().'.includes(ch)) continue;
    else return null;
  }
  if (s.startsWith('00')) s = '+' + s.slice(2);
  if (!s.startsWith('+')) {
    if (s.startsWith('09') && s.length === 10) s = '+963' + s.slice(1);
    else if (s.startsWith('9') && s.length === 9) s = '+963' + s;
    else if (s.startsWith('963')) s = '+' + s;
    else return null;
  }
  if (s.startsWith('+963')) return /^\+9639\d{8}$/.test(s) ? s : null;
  return /^\+[1-9]\d{7,14}$/.test(s) ? s : null;
}

export const phoneValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null =>
  !control.value || normalizePhone(control.value) ? null : { phone: true };

/** Mirrors the API rule: min 8 chars, at least one letter and one digit. */
export const passwordValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const v = control.value as string | null;
  if (!v) return null;
  return v.length >= 8 && /\p{L}/u.test(v) && /\d/.test(v) ? null : { password: true };
};

/** "+963933123456" → "0933 123 456" for display (international numbers unchanged). */
export function formatPhone(e164: string | null | undefined): string {
  if (!e164) return '';
  const m = /^\+963(9\d{2})(\d{3})(\d{3})$/.exec(e164);
  return m ? `0${m[1]} ${m[2]} ${m[3]}` : e164;
}
