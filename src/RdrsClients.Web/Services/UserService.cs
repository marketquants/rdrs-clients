using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

/// <summary>
/// Forms login on the old XAF user table. XAF stored passwords in the ASP.NET Identity V2 hash
/// format, which PasswordHasher still verifies; on a successful login the hash is upgraded to V3.
/// </summary>
public class UserService(IDbContextFactory<RdrsDbContext> dbf)
{
    public const string AdminRole = "Administrators";
    public const string OperatorRole = "Operator";
    private static readonly PasswordHasher<AppUser> Hasher = new();

    // XPObjectType.OID of RDRSClientsList.Module.BusinessObjects.ApplicationUser in the old database.
    private const int ApplicationUserObjectType = 1;

    public async Task<(AppUser? User, string? Error)> CheckPasswordAsync(string userName, string password)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var user = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.UserName == userName);
        if (user is null || user.IsActive == false)
            return (null, "Wrong user name or password.");
        if (string.IsNullOrEmpty(user.StoredPassword))
            return (null, "This account has no password yet. Ask an administrator to set one.");

        var result = Hasher.VerifyHashedPassword(user, user.StoredPassword, password);
        if (result == PasswordVerificationResult.Failed)
            return (null, "Wrong user name or password.");
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.StoredPassword = Hasher.HashPassword(user, password);
            await db.SaveChangesAsync();
        }
        return (user, null);
    }

    public static ClaimsPrincipal Principal(AppUser u)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.UserName ?? ""),
        };
        claims.AddRange(u.UserRoles.Where(r => r.Role?.Name != null).Select(r => new Claim(ClaimTypes.Role, r.Role!.Name!)));
        if (u.IsAdmin && !claims.Any(c => c.Type == ClaimTypes.Role && c.Value == AdminRole))
            claims.Add(new Claim(ClaimTypes.Role, AdminRole));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));
    }

    public static Guid? UserId(ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<List<AppUser>> ListAsync()
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).AsNoTracking().OrderBy(u => u.UserName).ToListAsync();
    }

    public async Task<List<AppRole>> RolesAsync()
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync();
    }

    public async Task SetPasswordAsync(string userName, string password)
    {
        if (password.Length < 6) throw new InvalidOperationException("Password must be at least 6 characters.");
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.FirstOrDefaultAsync(x => x.UserName == userName)
                ?? throw new InvalidOperationException($"User '{userName}' not found.");
        u.StoredPassword = Hasher.HashPassword(u, password);
        u.ChangePasswordOnFirstLogon = false;
        await db.SaveChangesAsync();
    }

    public async Task SetActiveAsync(Guid id, bool active)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.FirstAsync(x => x.Id == id);
        u.IsActive = active;
        await db.SaveChangesAsync();
    }

    /// <summary>Creates a user with the given role names (e.g. Operator, Administrators).</summary>
    public async Task CreateAsync(string userName, string password, IEnumerable<string> roleNames)
    {
        await using var db = await dbf.CreateDbContextAsync();
        if (await db.Users.AnyAsync(u => u.UserName == userName))
            throw new InvalidOperationException($"User '{userName}' already exists.");
        var u = new AppUser { Id = Guid.NewGuid(), UserName = userName, IsActive = true, ChangePasswordOnFirstLogon = false, ObjectType = ApplicationUserObjectType };
        u.StoredPassword = Hasher.HashPassword(u, password);
        db.Users.Add(u);
        var roles = await db.Roles.Where(r => roleNames.Contains(r.Name!)).ToListAsync();
        foreach (var r in roles)
            db.UserRoles.Add(new UserRole { Id = Guid.NewGuid(), UserId = u.Id, RoleId = r.Id, OptimisticLockField = 0 });
        await db.SaveChangesAsync();
    }
}
