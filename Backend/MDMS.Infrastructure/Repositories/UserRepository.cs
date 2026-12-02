using MDMS.Application.Abstractions;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Repositories;

public sealed class UserRepository(MdmsDbContext dbContext) : IUserRepository
{
    public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        dbContext.Users
            .Include(user => user.Zone)
            .SingleOrDefaultAsync(user => user.Email == normalizedEmail, cancellationToken);

    public Task<bool> AnyUsersAsync(CancellationToken cancellationToken) =>
        dbContext.Users.AnyAsync(cancellationToken);

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.Users
            .AsNoTracking()
            .OrderBy(user => user.FullName)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(AppUser user, CancellationToken cancellationToken)
    {
        await dbContext.Users.AddAsync(user, cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
