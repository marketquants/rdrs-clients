using Microsoft.EntityFrameworkCore;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

public class ContactService(IDbContextFactory<RdrsDbContext> dbf)
{
    public async Task<List<Contact>> ListAsync()
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.Contacts.AsNoTracking().OrderBy(c => c.CompanyName).ThenBy(c => c.Name).ToListAsync();
    }

    public async Task<Contact?> GetAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.Contacts.AsNoTracking()
            .Include(c => c.CreditInfos).ThenInclude(ci => ci.Emails)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task<List<Contact>> SearchAsync(string? text, int take = 50)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var q = db.Contacts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = text.Trim();
            q = q.Where(c => c.Name!.Contains(t) || c.CompanyName!.Contains(t) || c.Phone!.Contains(t) || c.Email!.Contains(t));
        }
        return await q.OrderBy(c => c.Name).Take(take).ToListAsync();
    }

    public static List<string> Validate(Contact c)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(c.Name)) e.Add("Name is required.");
        if (string.IsNullOrWhiteSpace(c.CompanyName)) e.Add("Company Name is required.");
        if (!string.IsNullOrWhiteSpace(c.Email) && c.Email.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Any(x => !x.Contains('@')))
            e.Add("Email address does not look right.");
        return e;
    }

    public async Task<Contact> SaveAsync(Contact input)
    {
        await using var db = await dbf.CreateDbContextAsync();
        Contact e;
        if (input.Id == 0)
        {
            e = new Contact();
            db.Contacts.Add(e);
        }
        else
        {
            e = await db.Contacts.FirstAsync(c => c.Id == input.Id);
            db.Entry(e).Property(x => x.OptimisticLockField).OriginalValue = input.OptimisticLockField;
        }
        e.Name = input.Name?.Trim();
        e.CompanyName = input.CompanyName?.Trim();
        e.Designation = input.Designation;
        e.Phone = input.Phone?.Trim();
        e.Email = input.Email?.Trim();
        e.Address = input.Address;
        e.CommunicationReason = input.CommunicationReason;
        e.OtherInfo = input.OtherInfo;
        e.Instruction = input.Instruction;
        e.Title = input.Title;
        e.ResponsiblePerson = input.ResponsiblePerson;
        await db.SaveChangesAsync();
        return e;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        if (await db.CreditInfos.AnyAsync(c => c.ContactId == id)) return false;
        var e = await db.Contacts.FirstAsync(c => c.Id == id);
        RdrsDbContext.SoftDelete(e);
        await db.SaveChangesAsync();
        return true;
    }
}
