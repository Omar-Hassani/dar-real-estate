import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { InputTextModule } from 'primeng/inputtext';
import { SelectModule } from 'primeng/select';
import { finalize, switchMap } from 'rxjs';
import { ApiService, apiFieldErrors } from '../../../../core/api/api.service';
import { Language, MyProfileDto, UpdateProfileRequest, UploadedFileDto } from '../../../../core/api/models';
import { AuthService } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { Avatar } from '../../../../shared/ui/avatar/avatar';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { Icon } from '../../../../shared/ui/icon/icon';
import { VerifiedBadge } from '../../../../shared/ui/verified-badge/verified-badge';
import { formatPhone, normalizePhone, phoneValidator } from '../../../../shared/utils/phone';
import { ChangePassword } from '../../components/change-password/change-password';

/** Countries offered for "country of residence": Syria first, then where most Syrians abroad live. */
const COUNTRIES = ['SY', 'LB', 'TR', 'JO', 'IQ', 'AE', 'SA', 'QA', 'KW', 'EG', 'DE', 'SE', 'NL', 'AT', 'FR', 'GB', 'DK', 'NO', 'CA', 'US'];
const MAX_AVATAR_MB = 10;

/** /dashboard/profile — picture, name, WhatsApp, email, language, country; password; sessions. */
@Component({
  selector: 're-profile',
  imports: [ReactiveFormsModule, TranslocoPipe, ButtonModule, InputTextModule, SelectModule, Avatar, FieldError, Icon, VerifiedBadge, ChangePassword],
  templateUrl: './profile.html',
  styleUrl: './profile.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class Profile {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly language = inject(LanguageService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly profile = signal<MyProfileDto | null>(null);
  protected readonly saving = signal(false);
  protected readonly uploading = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});
  protected readonly maxAvatarMb = MAX_AVATAR_MB;

  protected readonly form = this.fb.group({
    fullName: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(150)]],
    whatsAppNumber: ['', phoneValidator],
    email: ['', [Validators.email, Validators.maxLength(256)]],
    preferredLanguage: this.fb.control<Language>('Arabic'),
    countryOfResidence: this.fb.control<string | null>(null)
  });

  protected readonly phone = computed(() => formatPhone(this.profile()?.phoneNumber));

  protected readonly languages = computed(() => [
    { value: 'Arabic' as Language, label: 'العربية' },
    { value: 'English' as Language, label: 'English' }
  ]);

  /** Country names in the interface language (Intl), e.g. "تركيا" / "Turkey". */
  protected readonly countries = computed(() => {
    const names = new Intl.DisplayNames([this.language.lang()], { type: 'region' });
    return COUNTRIES.map(code => ({ value: code, label: names.of(code) ?? code }));
  });

  constructor() {
    this.api.get<MyProfileDto>('users/me', undefined, { silent: true }).subscribe(p => this.apply(p));
  }

  protected save(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const request: UpdateProfileRequest = {
      fullName: v.fullName.trim(),
      whatsAppNumber: normalizePhone(v.whatsAppNumber) ?? null,
      email: v.email.trim() || null,
      preferredLanguage: v.preferredLanguage,
      countryOfResidence: v.countryOfResidence
    };
    this.saving.set(true);
    this.serverErrors.set({});
    this.api.put<MyProfileDto>('users/me', request)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: p => {
          this.apply(p);
          this.notify.success('dashboard.profile.saved');
          this.auth.reloadUser().subscribe({ error: () => undefined });
        },
        error: error => this.serverErrors.set(apiFieldErrors(error))
      });
  }

  protected onAvatar(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!file.type.startsWith('image/')) { this.notify.error('dashboard.profile.avatarType'); return; }
    if (file.size > MAX_AVATAR_MB * 1024 * 1024) { this.notify.error('dashboard.profile.avatarSize', { max: MAX_AVATAR_MB }); return; }

    const form = new FormData();
    form.append('file', file, file.name);
    this.uploading.set(true);
    this.api.put<UploadedFileDto>('users/me/avatar', form, { skipLoading: true }).pipe(
      switchMap(() => this.auth.reloadUser()),
      finalize(() => this.uploading.set(false))
    ).subscribe(user => {
      this.profile.update(p => (p ? { ...p, avatarUrl: user.avatarUrl } : p));
      this.notify.success('dashboard.profile.avatarSaved');
    });
  }

  protected async removeAvatar(): Promise<void> {
    if (!(await this.confirm.ask({ danger: true, title: 'dashboard.profile.removeAvatarTitle', message: 'dashboard.profile.removeAvatarText' }))) return;
    this.uploading.set(true);
    this.api.delete('users/me/avatar', { skipLoading: true }).pipe(
      switchMap(() => this.auth.reloadUser()),
      finalize(() => this.uploading.set(false))
    ).subscribe(() => this.profile.update(p => (p ? { ...p, avatarUrl: null } : p)));
  }

  protected async logoutEverywhere(): Promise<void> {
    if (await this.confirm.ask({ title: 'dashboard.profile.logoutAllTitle', message: 'dashboard.profile.logoutAllText', acceptLabel: 'dashboard.profile.logoutAll' })) {
      this.auth.logout(true);
    }
  }

  private apply(p: MyProfileDto): void {
    this.profile.set(p);
    this.form.reset({
      fullName: p.fullName,
      whatsAppNumber: formatPhone(p.whatsAppNumber),
      email: p.email ?? '',
      preferredLanguage: p.preferredLanguage,
      countryOfResidence: p.countryOfResidence ?? null
    });
  }
}
