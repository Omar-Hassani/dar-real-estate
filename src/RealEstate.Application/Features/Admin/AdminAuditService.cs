using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Pagination;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

public sealed class AuditLogsQuery : PaginationParams
{
    /// <summary>Entity type, e.g. "Listing", "ApplicationUser", "Agency".</summary>
    public string? EntityName { get; set; }
    public string? EntityId { get; set; }
    public Guid? UserId { get; set; }
    public AuditAction? Action { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public sealed class AuditLogDto
{
    public long Id { get; init; }
    public DateTime Timestamp { get; init; }
    public Guid? UserId { get; init; }
    public string? UserName { get; init; }
    public AuditAction Action { get; init; }
    public string EntityName { get; init; } = default!;
    public string EntityId { get; init; } = default!;
    public IReadOnlyList<string> ChangedColumns { get; init; } = [];
    /// <summary>JSON objects of the changed values (null for creations / deletions where not applicable).</summary>
    public string? OldValues { get; init; }
    public string? NewValues { get; init; }
    public string? IpAddress { get; init; }
}

public interface IAdminAuditService
{
    Task<PagedResult<AuditLogDto>> GetAsync(AuditLogsQuery query, CancellationToken ct);
    /// <summary>Entity names present in the log (filter options).</summary>
    Task<IReadOnlyList<string>> GetEntityNamesAsync(CancellationToken ct);
}

/// <summary>Read-only access to the audit trail written by the SaveChanges interceptor (admins only).</summary>
public sealed class AdminAuditService(IApplicationDbContext db) : IAdminAuditService
{
    public async Task<PagedResult<AuditLogDto>> GetAsync(AuditLogsQuery query, CancellationToken ct)
    {
        var logs = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.EntityName)) logs = logs.Where(l => l.EntityName == query.EntityName);
        if (!string.IsNullOrWhiteSpace(query.EntityId)) logs = logs.Where(l => l.EntityId == query.EntityId.Trim());
        if (query.UserId.HasValue) logs = logs.Where(l => l.UserId == query.UserId);
        if (query.Action.HasValue) logs = logs.Where(l => l.Action == query.Action);
        if (query.From.HasValue) logs = logs.Where(l => l.Timestamp >= query.From.Value);
        if (query.To.HasValue) logs = logs.Where(l => l.Timestamp < query.To.Value);

        var page = await logs
            .OrderByDescending(l => l.Id)
            .Select(l => new
            {
                l.Id, l.Timestamp, l.UserId, l.Action, l.EntityName, l.EntityId, l.ChangedColumns, l.OldValues, l.NewValues, l.IpAddress,
                // Soft-deleted users still get their name in the trail.
                UserName = db.Users.IgnoreQueryFilters().Where(u => u.Id == l.UserId).Select(u => u.FullName).FirstOrDefault()
            })
            .ToPagedResultAsync(query, ct);

        return page.Map(l => new AuditLogDto
        {
            Id = l.Id,
            Timestamp = l.Timestamp,
            UserId = l.UserId,
            UserName = l.UserName,
            Action = l.Action,
            EntityName = l.EntityName,
            EntityId = l.EntityId,
            ChangedColumns = SplitColumns(l.ChangedColumns),
            OldValues = l.OldValues,
            NewValues = l.NewValues,
            IpAddress = l.IpAddress
        });
    }

    public async Task<IReadOnlyList<string>> GetEntityNamesAsync(CancellationToken ct) =>
        await db.AuditLogs.AsNoTracking().Select(l => l.EntityName).Distinct().OrderBy(n => n).ToListAsync(ct);

    /// <summary>The interceptor stores the changed columns comma-separated.</summary>
    private static IReadOnlyList<string> SplitColumns(string? value) =>
        string.IsNullOrWhiteSpace(value) ? [] : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
