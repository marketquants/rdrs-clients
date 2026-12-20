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
        if (user is null)
            return (null, "Wrong user name or password.");
        if (string.IsNullOrEmpty(user.StoredPassword))
            return (null, "This account has no password yet. Ask an administrator to set one.");

        var result = Hasher.VerifyHashedPassword(user, user.StoredPassword, password);
        if (result == PasswordVerificationResult.Failed)
            return (null, "Wrong user name or password.");
        if (user.IsActive == false)
            return (null, "This account is locked. Ask an administrator to unlock it.");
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

    public const int MinPasswordLength = 6;

    private static void CheckPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new InvalidOperationException($"Password must be at least {MinPasswordLength} characters.");
    }

    public async Task SetPasswordAsync(string userName, string password)
    {
        CheckPassword(password);
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.FirstOrDefaultAsync(x => x.UserName == userName)
                ?? throw new InvalidOperationException($"User '{userName}' not found.");
        u.StoredPassword = Hasher.HashPassword(u, password);
        u.ChangePasswordOnFirstLogon = false;
        await db.SaveChangesAsync();
    }

    /// <summary>A signed-in user changes their own password; the current one must be right.</summary>
    public async Task ChangeOwnPasswordAsync(Guid id, string currentPassword, string newPassword)
    {
        CheckPassword(newPassword);
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.FirstAsync(x => x.Id == id);
        if (string.IsNullOrEmpty(u.StoredPassword) ||
            Hasher.VerifyHashedPassword(u, u.StoredPassword, currentPassword) == PasswordVerificationResult.Failed)
            throw new InvalidOperationException("Your current password is not right.");
        u.StoredPassword = Hasher.HashPassword(u, newPassword);
        u.ChangePasswordOnFirstLogon = false;
        await db.SaveChangesAsync();
    }

    /// <summary>Locks (active=false) or unlocks a user. Admins can't lock themselves or the last active admin.</summary>
    public async Task SetActiveAsync(Guid id, bool active, Guid? actingUserId = null)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.Include(x => x.UserRoles).ThenInclude(r => r.Role).FirstAsync(x => x.Id == id);
        if (!active)
        {
            if (id == actingUserId) throw new InvalidOperationException("You can't lock your own account.");
            if (u.IsAdmin && u.IsActive != false && await ActiveAdminCountAsync(db) <= 1)
                throw new InvalidOperationException("This is the last active administrator, so it can't be locked.");
        }
        u.IsActive = active;
        await db.SaveChangesAsync();
    }

    /// <summary>Makes a user an administrator, or turns an administrator back into a normal user.</summary>
    public async Task SetAdminAsync(Guid id, bool admin, Guid? actingUserId = null)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.Include(x => x.UserRoles).ThenInclude(r => r.Role).FirstAsync(x => x.Id == id);
        if (u.IsAdmin == admin) return;
        if (!admin)
        {
            if (id == actingUserId) throw new InvalidOperationException("You can't remove your own administrator access.");
            if (u.IsActive != false && await ActiveAdminCountAsync(db) <= 1)
                throw new InvalidOperationException("This is the last active administrator.");
            db.UserRoles.RemoveRange(u.UserRoles.Where(r => r.Role?.IsAdministrative == true || r.Role?.Name == AdminRole));
            await AddRolesAsync(db, u, UserRoleNames(false));
        }
        else
        {
            await AddRolesAsync(db, u, UserRoleNames(true));
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Role names given to new users: admins get Administrators, normal users Operator + Default (as in the old app).</summary>
    public static string[] UserRoleNames(bool admin) => admin ? new[] { AdminRole } : new[] { OperatorRole, "Default" };

    private static async Task AddRolesAsync(RdrsDbContext db, AppUser u, IEnumerable<string> roleNames)
    {
        var have = u.UserRoles.Select(r => r.RoleId).ToHashSet();
        var roles = await db.Roles.Where(r => roleNames.Contains(r.Name!)).ToListAsync();
        foreach (var r in roles.Where(r => !have.Contains(r.Id)))
            db.UserRoles.Add(new UserRole { Id = Guid.NewGuid(), UserId = u.Id, RoleId = r.Id, OptimisticLockField = 0 });
    }

    private static Task<int> ActiveAdminCountAsync(RdrsDbContext db) =>
        db.Users.CountAsync(u => u.IsActive != false && u.UserRoles.Any(r => r.Role!.IsAdministrative == true));

    /// <summary>Current state of a signed-in user, used to end sessions of locked users and refresh admin access.</summary>
    public async Task<(bool CanSignIn, bool IsAdmin)> SessionStateAsync(Guid id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var u = await db.Users.Include(x => x.UserRoles).ThenInclude(r => r.Role).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (u is null || u.IsActive == false || string.IsNullOrEmpty(u.StoredPassword)) return (false, false);
        return (true, u.IsAdmin);
    }

    public async Task<AppUser?> FindAsync(Guid id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
    }

    /// <summary>Creates a user with the given role names (e.g. Operator, Administrators).</summary>
    public async Task CreateAsync(string userName, string password, IEnumerable<string> roleNames)
    {
        userName = userName.Trim();
        if (userName.Length == 0) throw new InvalidOperationException("Enter a user name.");
        CheckPassword(password);
        await using var db = await dbf.CreateDbContextAsync();
        if (await db.Users.AnyAsync(u => u.UserName == userName))
            throw new InvalidOperationException($"User '{userName}' already exists.");
        var u = new AppUser { Id = Guid.NewGuid(), UserName = userName, IsActive = true, ChangePasswordOnFirstLogon = false, ObjectType = ApplicationUserObjectType };
        u.StoredPassword = Hasher.HashPassword(u, password);
        db.Users.Add(u);
        await AddRolesAsync(db, u, roleNames);
        await db.SaveChangesAsync();
    }
}
