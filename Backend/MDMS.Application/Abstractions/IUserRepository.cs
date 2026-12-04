using MDMS.Domain.Entities;

namespace MDMS.Application.Abstractions;

public interface IUserRepository
{
    Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);
    Task<AppUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> AnyUsersAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken);
    Task<bool> TryAddAsync(AppUser user, CancellationToken cancellationToken);
    Task AddAuditLogAsync(AuditLog auditLog, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
