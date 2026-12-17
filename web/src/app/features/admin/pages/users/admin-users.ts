import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DrawerModule } from 'primeng/drawer';
import { InputTextModule } from 'primeng/inputtext';
import { catchError, debounceTime, distinctUntilChanged, finalize, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AccountType, AdminUserDetailsDto, AdminUserDto, BanUserRequest, PagedResult } from '../../../../core/api/models';
import { AuthService, Role } from '../../../../core/auth/auth.service';
import { LanguageService } from '../../../../core/i18n/language.service';
import { NotifyService } from '../../../../core/services/notify.service';
import { SeoService } from '../../../../core/services/seo.service';
import { RelativeTimePipe } from '../../../../shared/pipes/relative-time.pipe';
import { ConfirmService } from '../../../../shared/ui/confirm-dialog/confirm.service';
import { Icon } from '../../../../shared/ui/icon/icon';
import { formatPhone } from '../../../../shared/utils/phone';
import { ReasonDialog, ReasonResult } from '../../components/reason-dialog/reason-dialog';

interface UsersQuery { q: string; accountType: AccountType | null; banned: boolean | null; page: number; reload: number }

const ROLES: Role[] = ['User', 'Agency', 'Moderator', 'Admin'];

/** /admin/users?q= — search accounts, see activity, ban / unban, change roles (admins only). */
@Component({
  selector: 're-admin-users',
  imports: [ReactiveFormsModule, TranslocoPipe, RelativeTimePipe, DrawerModule, InputTextModule, Icon, ReasonDialog],
  templateUrl: './admin-users.html',
  styleUrl: './admin-users.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AdminUsers {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly confirm = inject(ConfirmService);
  private readonly transloco = inject(TranslocoService);
  private readonly auth = inject(AuthService);
  protected readonly language = inject(LanguageService);

  protected readonly types: (AccountType | null)[] = [null, 'Individual', 'Agency', 'Admin'];
  protected readonly roles = ROLES;
  private readonly initialQ = inject(ActivatedRoute).snapshot.queryParamMap.get('q') ?? '';
  protected readonly search = new FormControl(this.initialQ, { nonNullable: true });
  protected readonly query = signal<UsersQuery>({ q: this.initialQ, accountType: null, banned: null, page: 1, reload: 0 });

  protected readonly selected = signal<AdminUserDetailsDto | null>(null);
  protected readonly drawerOpen = signal(false);
  protected readonly busy = signal(false);
  protected readonly banOpen = signal(false);
  protected readonly draftRoles = signal<ReadonlySet<Role>>(new Set());

  protected readonly result = toSignal(
    toObservable(this.query).pipe(switchMap(q =>
      this.api.getPaged<AdminUserDto>('admin/users', {
        q: q.q || null, accountType: q.accountType, isBanned: q.banned, page: q.page, pageSize: 20
      }, { silent: true }).pipe(catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as PagedResult<AdminUserDto> | null | undefined });

  protected readonly isSelf = computed(() => this.selected()?.user.id === this.auth.user()?.id);
  protected readonly rolesChanged = computed(() => {
    const current = new Set(this.selected()?.roles ?? []);
    const draft = this.draftRoles();
    return current.size !== draft.size || [...draft].some(r => !current.has(r));
  });

  protected readonly phone = formatPhone;

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.users.title'), noIndex: true });
    this.search.valueChanges.pipe(debounceTime(400), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe(q => this.query.update(s => ({ ...s, q: q.trim(), page: 1 })));
  }

  protected setType(accountType: AccountType | null): void {
    this.query.update(q => ({ ...q, accountType, page: 1 }));
  }

  protected toggleBanned(): void {
    this.query.update(q => ({ ...q, banned: q.banned ? null : true, page: 1 }));
  }

  protected goPage(page: number): void {
    this.query.update(q => ({ ...q, page }));
  }

  protected open(user: AdminUserDto): void {
    this.selected.set(null);
    this.drawerOpen.set(true);
    this.load(user.id);
  }

  protected toggleRole(role: Role): void {
    this.draftRoles.update(set => {
      const next = new Set(set);
      if (next.has(role)) next.delete(role); else next.add(role);
      if (!next.size) next.add('User');   // an account always keeps at least the basic role
      return next;
    });
  }

  protected saveRoles(): void {
    const user = this.selected()?.user;
    if (!user || this.busy()) return;
    this.busy.set(true);
    this.api.put(`admin/users/${user.id}/roles`, { roles: [...this.draftRoles()] })
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe(() => { this.notify.success('admin.users.rolesSaved'); this.load(user.id); });
  }

  protected ban(result: ReasonResult): void {
    const user = this.selected()?.user;
    if (!user) return;
    const body: BanUserRequest = { reason: result.reason, until: result.until ? result.until.toISOString() : null };
    this.busy.set(true);
    this.api.post(`admin/users/${user.id}/ban`, body)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe(() => { this.banOpen.set(false); this.notify.success('admin.users.banned'); this.refresh(user.id); });
  }

  protected async unban(): Promise<void> {
    const user = this.selected()?.user;
    if (!user || this.busy()) return;
    if (!(await this.confirm.ask({ title: 'admin.users.unbanTitle', message: 'admin.users.unbanText', acceptLabel: 'admin.users.unban', params: { name: user.fullName } }))) return;
    this.busy.set(true);
    this.api.post(`admin/users/${user.id}/unban`)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe(() => { this.notify.success('admin.users.unbanned'); this.refresh(user.id); });
  }

  private load(id: string): void {
    this.api.get<AdminUserDetailsDto>(`admin/users/${id}`).subscribe({
      next: d => { this.selected.set(d); this.draftRoles.set(new Set(d.roles as Role[])); },
      error: () => this.drawerOpen.set(false)
    });
  }

  private refresh(id: string): void {
    this.load(id);
    this.query.update(q => ({ ...q, reload: q.reload + 1 }));
  }
}
