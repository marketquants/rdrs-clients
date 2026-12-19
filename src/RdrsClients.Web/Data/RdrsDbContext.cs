using Microsoft.EntityFrameworkCore;

namespace RdrsClients.Web.Data;

/// <summary>
/// Maps the existing XAF database as it is. No schema changes: table and column names
/// stay the same so the old data works from day one.
/// </summary>
public class RdrsDbContext(DbContextOptions<RdrsDbContext> options) : DbContext(options)
{
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<CreditInfo> CreditInfos => Set<CreditInfo>();
    public DbSet<ChallanInfo> Challans => Set<ChallanInfo>();
    public DbSet<EmailNotification> Emails => Set<EmailNotification>();
    public DbSet<VatRate> VatRates => Set<VatRate>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AppRole> Roles => Set<AppRole>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Contact>(e =>
        {
            e.ToTable("RDRSContact");
            e.Property(x => x.Id).HasColumnName("OID");
            e.Property(x => x.Title).HasColumnName("Initial");
        });

        b.Entity<CreditInfo>(e =>
        {
            e.ToTable("CreditInfo");
            e.Property(x => x.Id).HasColumnName("OID");
            e.Property(x => x.OwnerId).HasColumnName("Owner");
            e.Property(x => x.ContactId).HasColumnName("ContactPerson");
            e.HasOne(x => x.Contact).WithMany(c => c.CreditInfos).HasForeignKey(x => x.ContactId);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        });

        b.Entity<ChallanInfo>(e =>
        {
            e.ToTable("ChallanInfo");
            e.Property(x => x.Id).HasColumnName("OID");
            e.Property(x => x.CreditInfoId).HasColumnName("CreditInfo");
            e.HasOne(x => x.CreditInfo).WithMany(c => c.Challans).HasForeignKey(x => x.CreditInfoId);
        });

        b.Entity<EmailNotification>(e =>
        {
            e.ToTable("EmailNotification");
            e.Property(x => x.Id).HasColumnName("OID");
            e.Property(x => x.CreditInfoId).HasColumnName("CreditInfo");
            e.HasOne(x => x.CreditInfo).WithMany(c => c.Emails).HasForeignKey(x => x.CreditInfoId);
        });

        b.Entity<VatRate>(e =>
        {
            e.ToTable("VATInfo");
            e.Property(x => x.Id).HasColumnName("OID");
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("PermissionPolicyUser");
            e.Property(x => x.Id).HasColumnName("Oid").ValueGeneratedNever();
        });

        b.Entity<AppRole>(e =>
        {
            e.ToTable("PermissionPolicyRole");
            e.Property(x => x.Id).HasColumnName("Oid").ValueGeneratedNever();
        });

        b.Entity<UserRole>(e =>
        {
            e.ToTable("PermissionPolicyUserUsers_PermissionPolicyRoleRoles");
            e.Property(x => x.Id).HasColumnName("OID").ValueGeneratedNever();
            e.Property(x => x.UserId).HasColumnName("Users");
            e.Property(x => x.RoleId).HasColumnName("Roles");
            e.HasOne(x => x.User).WithMany(u => u.UserRoles).HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId);
        });

        // Old XAF conventions on every table: soft delete and an optimistic-lock counter.
        b.Entity<Contact>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<CreditInfo>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<ChallanInfo>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<EmailNotification>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<VatRate>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<AppUser>().HasQueryFilter(x => x.GCRecord == null);
        b.Entity<AppRole>().HasQueryFilter(x => x.GCRecord == null);

        foreach (var t in b.Model.GetEntityTypes().Where(t => typeof(XpoEntity).IsAssignableFrom(t.ClrType)))
            b.Entity(t.ClrType).Property(nameof(XpoEntity.OptimisticLockField)).IsConcurrencyToken();

        // Enums are stored as int; float columns are SQL float (double).
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        foreach (var entry in ChangeTracker.Entries<XpoEntity>())
        {
            if (entry.State is EntityState.Added)
                entry.Entity.OptimisticLockField = 0;
            else if (entry.State is EntityState.Modified)
                entry.Entity.OptimisticLockField = (entry.Entity.OptimisticLockField ?? 0) + 1;
        }
        return base.SaveChangesAsync(ct);
    }

    /// <summary>Soft delete the way XPO did: GCRecord gets a random non-null number.</summary>
    public static void SoftDelete(XpoEntity entity) => entity.GCRecord = Random.Shared.Next(1, int.MaxValue);
}
