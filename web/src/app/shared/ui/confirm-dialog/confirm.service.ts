import { inject, Injectable } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { ConfirmationService } from 'primeng/api';

export interface ConfirmOptions {
  /** Translation keys */
  title?: string;
  message?: string;
  acceptLabel?: string;
  params?: Record<string, unknown>;
  danger?: boolean;
}

/**
 * Promise-based, translated confirmation over the single <p-confirmdialog> mounted in the Shell.
 *   if (await confirm.ask({ danger: true })) { ... }
 */
@Injectable({ providedIn: 'root' })
export class ConfirmService {
  private readonly confirmation = inject(ConfirmationService);
  private readonly transloco = inject(TranslocoService);

  ask(options: ConfirmOptions = {}): Promise<boolean> {
    const t = (key: string) => this.transloco.translate(key, options.params);
    return new Promise(resolve => {
      this.confirmation.confirm({
        header: t(options.title ?? (options.danger ? 'components.confirm.deleteTitle' : 'components.confirm.title')),
        message: t(options.message ?? 'components.confirm.deleteText'),
        acceptLabel: t(options.acceptLabel ?? (options.danger ? 'common.delete' : 'common.confirm')),
        rejectLabel: t('common.cancel'),
        acceptButtonProps: { severity: options.danger ? 'danger' : 'primary' },
        rejectButtonProps: { severity: 'secondary', text: true },
        accept: () => resolve(true),
        reject: () => resolve(false)
      });
    });
  }
}
