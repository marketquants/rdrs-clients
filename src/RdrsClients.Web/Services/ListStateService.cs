using Microsoft.EntityFrameworkCore;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

/// <summary>
/// Saves each user's list filters, search text and sorting, per list.
/// Uses the old XAF ModelDifference / ModelDifferenceAspect tables, which is where the old app kept
/// per-user list settings, so no new table or extra database permission is needed. Our rows use their
/// own ContextId, so they never mix with the old XAF rows. The aspect's Xml column holds JSON.
/// </summary>
public class ListStateService(IDbContextFactory<RdrsDbContext> dbf, ILogger<ListStateService> log)
{
    public const string ContextId = "RdrsClients.Web";

    public async Task<string?> GetAsync(Guid userId, string listKey)
    {
        try
        {
            await using var db = await dbf.CreateDbContextAsync();
            var user = userId.ToString();
            return await db.Database.SqlQuery<string>($"""
                SELECT TOP 1 a.Xml AS Value
                FROM ModelDifferenceAspect a JOIN ModelDifference d ON a.Owner = d.Oid
                WHERE d.UserId = {user} AND d.ContextId = {ContextId} AND a.Name = {listKey}
                  AND a.GCRecord IS NULL AND d.GCRecord IS NULL
                """).FirstOrDefaultAsync();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not read saved filters for {List}", listKey);
            return null;
        }
    }

    /// <summary>Saves the state; null or empty JSON removes it.</summary>
    public async Task SaveAsync(Guid userId, string listKey, string? json)
    {
        try
        {
            await using var db = await dbf.CreateDbContextAsync();
            var user = userId.ToString();
            if (string.IsNullOrEmpty(json))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE a FROM ModelDifferenceAspect a JOIN ModelDifference d ON a.Owner = d.Oid
                    WHERE d.UserId = {user} AND d.ContextId = {ContextId} AND a.Name = {listKey}
                    """);
                return;
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @d uniqueidentifier = (SELECT TOP 1 Oid FROM ModelDifference WHERE UserId = {user} AND ContextId = {ContextId} AND GCRecord IS NULL);
                IF @d IS NULL
                BEGIN
                    SET @d = NEWID();
                    INSERT INTO ModelDifference (Oid, UserId, ContextId, Version, OptimisticLockField) VALUES (@d, {user}, {ContextId}, 0, 0);
                END
                UPDATE ModelDifferenceAspect SET Xml = {json} WHERE Owner = @d AND Name = {listKey} AND GCRecord IS NULL;
                IF @@ROWCOUNT = 0
                    INSERT INTO ModelDifferenceAspect (Oid, Name, Xml, Owner, OptimisticLockField) VALUES (NEWID(), {listKey}, {json}, @d, 0);
                """);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not save filters for {List}", listKey);
        }
    }
}
