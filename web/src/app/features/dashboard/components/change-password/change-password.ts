import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { TranslocoPipe } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { PasswordModule } from 'primeng/password';
import { finalize } from 'rxjs';
import { ApiService, apiFieldErrors } from '../../../../core/api/api.service';
import { ChangePasswordRequest } from '../../../../core/api/models';
import { NotifyService } from '../../../../core/services/notify.service';
import { FieldError } from '../../../../shared/ui/field-error/field-error';
import { passwordValidator } from '../../../../shared/utils/phone';

const matching: ValidatorFn = group =>
  group.get('newPassword')?.value === group.get('confirm')?.value ? null : { passwordMismatch: true };

/**
 * Change (or set the first) password. Accounts created with a phone code have no password yet:
 * the current password is then left empty.
 */
@Component({
  selector: 're-change-password',
  imports: [ReactiveFormsModule, TranslocoPipe, ButtonModule, PasswordModule, FieldError],
  templateUrl: './change-password.html',
  styleUrl: './change-password.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class ChangePassword {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly saving = signal(false);
  protected readonly serverErrors = signal<Record<string, string>>({});

  protected readonly form = this.fb.group({
    currentPassword: [''],
    newPassword: ['', [Validators.required, passwordValidator]],
    confirm: ['', Validators.required]
  }, { validators: matching });

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;
    const v = this.form.getRawValue();
    const request: ChangePasswordRequest = { currentPassword: v.currentPassword || null, newPassword: v.newPassword };
    this.saving.set(true);
    this.serverErrors.set({});
    this.api.post('auth/password/change', request)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: () => {
          this.notify.success('dashboard.profile.passwordChanged');
          this.form.reset();
        },
        error: error => this.serverErrors.set(apiFieldErrors(error))
      });
  }
}
