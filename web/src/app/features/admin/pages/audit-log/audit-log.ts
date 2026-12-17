import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormsModule, ReactiveFormsModule } from '@angular/forms';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { InputTextModule } from 'primeng/inputtext';
import { SelectModule } from 'primeng/select';
import { catchError, debounceTime, distinctUntilChanged, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../../../../core/api/api.service';
import { AUDIT_ACTIONS, AuditAction, AuditLogDto, PagedResult } from '../../../../core/api/models';
import { LanguageService } from '../../../../core/i18n/language.service';
import { SeoService } from '../../../../core/services/seo.service';
import { Icon } from '../../../../shared/ui/icon/icon';

interface AuditQuery { entityName: string | null; entityId: string; action: AuditAction | null; page: number }
interface DiffRow { column: string; before: string; after: string }

/** /admin/audit — who changed what and when (rows expand to a before / after table of the changed fields). */
@Component({
  selector: 're-audit-log',
  imports: [FormsModule, ReactiveFormsModule, TranslocoPipe, InputTextModule, SelectModule, Icon],
  templateUrl: './audit-log.html',
  styleUrl: './audit-log.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class AuditLog {
  private readonly api = inject(ApiService);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);

  protected readonly actions = AUDIT_ACTIONS;
  protected readonly query = signal<AuditQuery>({ entityName: null, entityId: '', action: null, page: 1 });
  protected readonly entityIdControl = new FormControl('', { nonNullable: true });
  protected readonly expanded = signal<number | null>(null);

  protected readonly entities = toSignal(
    this.api.get<string[]>('admin/audit-logs/entities', undefined, { skipLoading: true, silent: true }).pipe(catchError(() => of([] as string[]))),
    { initialValue: [] as string[] });

  protected readonly result = toSignal(
    toObservable(this.query).pipe(switchMap(q =>
      this.api.getPaged<AuditLogDto>('admin/audit-logs', {
        entityName: q.entityName, entityId: q.entityId || null, action: q.action, page: q.page, pageSize: 30
      }, { silent: true }).pipe(catchError(() => of(null)), startWith(undefined)))),
    { initialValue: undefined as PagedResult<AuditLogDto> | null | undefined });

  private readonly dateFormat = computed(() => new Intl.DateTimeFormat(this.language.locale(), {
    year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'
  }));

  constructor() {
    inject(SeoService).set({ title: this.transloco.translate('admin.audit.title'), noIndex: true });
    this.entityIdControl.valueChanges.pipe(debounceTime(400), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe(entityId => this.query.update(q => ({ ...q, entityId: entityId.trim(), page: 1 })));
  }

  protected setEntity(entityName: string | null): void {
    this.query.update(q => ({ ...q, entityName, page: 1 }));
  }

  protected setAction(action: AuditAction | null): void {
    this.query.update(q => ({ ...q, action, page: 1 }));
  }

  protected goPage(page: number): void {
    this.expanded.set(null);
    this.query.update(q => ({ ...q, page }));
  }

  protected toggle(id: number): void {
    this.expanded.update(current => (current === id ? null : id));
  }

  protected when(value: string): string {
    return this.dateFormat().format(new Date(value));
  }

  protected tone(action: AuditAction): string {
    return action === 'Created' ? 'good' : action === 'Updated' ? '' : 'bad';
  }

  /** Before / after values of the changed columns (all values for creations and deletions). */
  protected diff(log: AuditLogDto): DiffRow[] {
    const before = this.parse(log.oldValues);
    const after = this.parse(log.newValues);
    const columns = log.changedColumns.length ? log.changedColumns : [...new Set([...Object.keys(before), ...Object.keys(after)])];
    return columns.map(column => ({ column, before: this.show(before[column]), after: this.show(after[column]) }));
  }

  private parse(json: string | null): Record<string, unknown> {
    if (!json) return {};
    try { return JSON.parse(json) as Record<string, unknown>; } catch { return {}; }
  }

  private show(value: unknown): string {
    if (value === undefined) return '';
    if (value === null) return '∅';
    if (typeof value === 'object') return JSON.stringify(value);
    return String(value);
  }
}
