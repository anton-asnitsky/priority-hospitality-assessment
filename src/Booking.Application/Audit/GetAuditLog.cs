using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Domain.Common;
using FluentValidation;

namespace Booking.Application.Audit;

/// <summary>
/// F-45 (B-16, ADR 0014 section 3): the audit log, newest first, for Admins only. Optional filters: one entity
/// (<paramref name="EntityType"/> and <paramref name="EntityId"/>) and a time window (<paramref name="From"/>
/// inclusive, <paramref name="To"/> exclusive).
/// </summary>
public sealed record GetAuditLog(
    string? EntityType = null,
    string? EntityId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Page = 1,
    int PageSize = GetAuditLog.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
    public const int MaxPage = 10_000;
}

/// <summary>OpenAPI <c>AuditLogEntry</c>: ids, dates and amounts only (ADR 0015), never personal data.</summary>
public sealed record AuditLogRecord(
    long Id,
    string Action,
    string EntityType,
    string EntityId,
    string? UserId,
    DateTimeOffset Timestamp,
    JsonElement? Changes,
    string? CorrelationId);

/// <summary>OpenAPI <c>AuditLogPage</c>.</summary>
public sealed record AuditLogPage(IReadOnlyList<AuditLogRecord> Items, int Page, int PageSize, int TotalCount);

/// <summary>Read port for the audit log (ADR 0003: queries bypass repositories).</summary>
public interface IAuditLogQuery
{
    /// <returns>One page ordered by timestamp descending, then id descending (stable paging), and the total count.</returns>
    Task<(IReadOnlyList<AuditLogRecord> Items, int TotalCount)> FindAsync(GetAuditLog filter, int skip, int take, CancellationToken cancellationToken);
}

public static class AuditErrors
{
    /// <summary>Defence in depth behind the <c>AdminOnly</c> policy: the use case itself refuses non-admins.</summary>
    public static readonly DomainError AdminOnly = DomainError.Forbidden("forbidden", "Forbidden");
}

internal sealed class GetAuditLogValidator : AbstractValidator<GetAuditLog>
{
    public GetAuditLogValidator()
    {
        RuleFor(q => q.EntityType).Matches("^[A-Za-z]{1,64}$").When(q => q.EntityType is not null)
            .WithErrorCode("invalid_value").WithMessage("Use an entity type name such as Booking.");
        RuleFor(q => q.EntityId).Matches("^[A-Za-z0-9-]{1,64}$").When(q => q.EntityId is not null)
            .WithErrorCode("invalid_value").WithMessage("Use an id of letters, digits and hyphens (at most 64).");
        RuleFor(q => q.EntityType).NotNull().When(q => q.EntityId is not null)
            .WithErrorCode("required").WithMessage("Give entityType together with entityId.");
        RuleFor(q => q.To).GreaterThan(q => q.From).When(q => q.From is not null && q.To is not null)
            .WithErrorCode("invalid_value").WithMessage("to must be after from.");
        RuleFor(q => q.Page).InclusiveBetween(1, GetAuditLog.MaxPage).WithErrorCode("invalid_value")
            .WithMessage($"Page must be between 1 and {GetAuditLog.MaxPage}.");
        RuleFor(q => q.PageSize).InclusiveBetween(1, GetAuditLog.MaxPageSize).WithErrorCode("invalid_value")
            .WithMessage($"Page size must be between 1 and {GetAuditLog.MaxPageSize}.");
    }
}

internal sealed class GetAuditLogHandler(ICurrentUser currentUser, IAuditLogQuery auditLog) : IQueryHandler<GetAuditLog, AuditLogPage>
{
    public async Task<Result<AuditLogPage>> HandleAsync(GetAuditLog query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.Role != UserRole.Admin)
        {
            return Result.Failure<AuditLogPage>(AuditErrors.AdminOnly);
        }

        var (items, total) = await auditLog.FindAsync(query, (query.Page - 1) * query.PageSize, query.PageSize, cancellationToken);
        return Result.Success(new AuditLogPage(items, query.Page, query.PageSize, total));
    }
}
