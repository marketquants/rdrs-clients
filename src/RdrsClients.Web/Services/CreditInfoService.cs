using Microsoft.EntityFrameworkCore;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

public enum CreditList
{
    All,
    Unpaid,
    Paid,
    VatLive,
    TaxLive,
    VatSettle,
    TaxSettle,
}

public record SettleInput
{
    public DateTime? PaymentDate { get; set; } = DateTime.Today;
    public PaymentType PaymentType { get; set; } = PaymentType.BankTransfer;
    public bool VatDeduction { get; set; }
    public bool TaxDeduction { get; set; }
    public bool OtherDeduction { get; set; }
    public bool AccommodationDiscrepant { get; set; }
    public bool FoodDiscrepant { get; set; }
    public double? DeductedAccommodationAmount { get; set; }
    public double? DeductedFoodAmount { get; set; }
    public double? DeductedAccommodationVATPercent { get; set; }
    public double? DeductedFoodVATPercent { get; set; }
    public double? DeductedTaxAmount { get; set; }
    public double? OtherDeductionAmount { get; set; }
    public string? DeductionNoteCustomer { get; set; }
    public string? DeductionNoteGH { get; set; }
    public double? PaidAmount { get; set; }
    public bool SendPaymentConfirmation { get; set; } = true;
}

/// <summary>Business rules for Credit Info. Each rule number refers to the rebuild plan.</summary>
public class CreditInfoService(IDbContextFactory<RdrsDbContext> dbf)
{
    public static string Title(CreditList list) => list switch
    {
        CreditList.All => "All Credit Info",
        CreditList.Unpaid => "Unpaid Credit Info",
        CreditList.Paid => "Paid Listing",
        CreditList.VatLive => "VAT Live",
        CreditList.TaxLive => "TAX Live",
        CreditList.VatSettle => "VAT Settle",
        CreditList.TaxSettle => "TAX Settle",
        _ => list.ToString(),
    };

    /// <summary>Rule 11 (paid) and rule 12 (VAT/TAX Live vs Settle).</summary>
    public static IQueryable<CreditInfo> Filter(IQueryable<CreditInfo> q, CreditList list) => list switch
    {
        CreditList.Unpaid => q.Where(c => c.PaymentType == null || c.PaymentType == PaymentType.None),
        CreditList.Paid => q.Where(c => c.PaymentType != null && c.PaymentType != PaymentType.None),
        CreditList.VatLive => q.Where(c => c.SettleWithDeduction == true && c.VatDeductionFlag == true
                                           && !c.Challans.Any(h => h.SettlementType == SettlementType.Vat)),
        CreditList.TaxLive => q.Where(c => c.SettleWithDeduction == true && c.TaxDeductionFlag == true
                                           && !c.Challans.Any(h => h.SettlementType == SettlementType.Tax)),
        CreditList.VatSettle => q.Where(c => c.Challans.Any(h => h.SettlementType == SettlementType.Vat)),
        CreditList.TaxSettle => q.Where(c => c.Challans.Any(h => h.SettlementType == SettlementType.Tax)),
        _ => q,
    };

    public async Task<List<CreditInfo>> ListAsync(CreditList list)
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await Filter(db.CreditInfos, list)
            .Include(c => c.Contact)
            .Include(c => c.Emails)
            .AsNoTracking()
            .AsSplitQuery()
            .OrderByDescending(c => c.Id)
            .ToListAsync();
    }

    public async Task<CreditInfo?> GetAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        return await db.CreditInfos
            .Include(c => c.Contact)
            .Include(c => c.Owner)
            .Include(c => c.Challans)
            .Include(c => c.Emails)
            .AsSplitQuery()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    /// <summary>Rule 2: VAT rates are copied onto each new record (A for accommodation and venue, B for food).</summary>
    public async Task<CreditInfo> NewAsync(int? contactId = null)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var rates = await db.VatRates.AsNoTracking().ToListAsync();
        double rate(string name, double fallback) => rates.FirstOrDefault(r => r.Name == name)?.Percent ?? fallback;
        var a = rate("A", 15);
        var bRate = rate("B", 5);
        var c = new CreditInfo
        {
            ContactId = contactId,
            BillSubmissionDate = DateTime.Today,
            EventCheckOutDate = DateTime.Today,
            AccommodationAmount = 0,
            VenueAndLogisticsAmount = 0,
            FoodAmount = 0,
            AccommodationVAT = a,
            VenueAndLogisticsVAT = a,
            FoodVAT = bRate,
            DeductedAccommodationVATPercent = a,
            DeductedFoodVATPercent = bRate,
            PaymentType = PaymentType.None,
            PaidAmount = 0,
            SettleWithDeduction = false,
            VatDeductionFlag = false,
            TaxDeductionFlag = false,
            OtherDeductionFlag = false,
            ChallanReceiveFlag = false,
            SendPaymentConfirmation = true,
            IsDeductedAccommodationAmountDiscrepant = false,
            IsDeductedFoodAmountDiscrepant = false,
        };
        if (contactId is not null)
            c.Contact = await db.Contacts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contactId);
        return c;
    }

    /// <summary>Validate action: the fields the old form marked as required (*).</summary>
    public static List<string> Validate(CreditInfo c)
    {
        var errors = new List<string>();
        if (c.ContactId is null) errors.Add("Contact Person is required.");
        if (c.BillSubmissionDate is null) errors.Add("Bill Submission Date is required.");
        if (string.IsNullOrWhiteSpace(c.BillNumbers)) errors.Add("Mushak 6.3 / Bill Numbers is required.");
        if (c.TotalAmount <= 0) errors.Add("At least one amount must be more than zero.");
        if (new[] { c.AccommodationAmount, c.VenueAndLogisticsAmount, c.FoodAmount }.Any(v => v < 0))
            errors.Add("Amounts cannot be negative.");
        return errors;
    }

    /// <summary>
    /// Saves the record. Rule 3/4: the Bill Summary Number is RDRS/GH/ + ID, issued on the first save
    /// (the old app only filled it on the second save).
    /// </summary>
    public async Task<CreditInfo> SaveAsync(CreditInfo input, Guid? userId)
    {
        await using var db = await dbf.CreateDbContextAsync();
        CreditInfo entity;
        if (input.Id == 0)
        {
            entity = new CreditInfo { OwnerId = userId };
            db.CreditInfos.Add(entity);
        }
        else
        {
            entity = await db.CreditInfos.FirstAsync(c => c.Id == input.Id);
            db.Entry(entity).Property(e => e.OptimisticLockField).OriginalValue = input.OptimisticLockField;
        }

        CopyEditableFields(input, entity);
        if (entity.IsDeductedAccommodationAmountDiscrepant != true)
            entity.DeductedAccommodationAmount = entity.DefaultDeductedAccommodationAmount;
        if (entity.IsDeductedFoodAmountDiscrepant != true)
            entity.DeductedFoodAmount = entity.DefaultDeductedFoodAmount;

        await db.SaveChangesAsync();

        if (string.IsNullOrEmpty(entity.BillSummaryNumber))
        {
            entity.BillSummaryNumber = CreditInfo.BillNumberFor(entity.Id);
            await db.SaveChangesAsync();
        }
        return entity;
    }

    private static void CopyEditableFields(CreditInfo s, CreditInfo d)
    {
        d.ContactId = s.ContactId;
        d.BillSubmissionDate = s.BillSubmissionDate;
        d.BillNumbers = s.BillNumbers?.Trim();
        d.EventCheckOutDate = s.EventCheckOutDate;
        d.AccommodationAmount = s.AccommodationAmount ?? 0;
        d.AccommodationVAT = s.AccommodationVAT;
        d.VenueAndLogisticsAmount = s.VenueAndLogisticsAmount ?? 0;
        d.VenueAndLogisticsVAT = s.VenueAndLogisticsVAT;
        d.FoodAmount = s.FoodAmount ?? 0;
        d.FoodVAT = s.FoodVAT;
        d.NoteCustomer = s.NoteCustomer;
        d.NoteGH = s.NoteGH;
        d.DeductedAccommodationVATPercent = s.DeductedAccommodationVATPercent;
        d.DeductedFoodVATPercent = s.DeductedFoodVATPercent;
        // Defaults the old app always stored on new records.
        d.PaymentType ??= PaymentType.None;
        d.PaidAmount ??= 0;
        d.SettleWithDeduction ??= false;
        d.VatDeductionFlag ??= false;
        d.TaxDeductionFlag ??= false;
        d.OtherDeductionFlag ??= false;
        d.ChallanReceiveFlag ??= false;
        d.IsDeductedAccommodationAmountDiscrepant ??= false;
        d.IsDeductedFoodAmountDiscrepant ??= false;
        d.SendPaymentConfirmation ??= true;
    }

    /// <summary>Pre-fills the Settle with Deduction popup from the record (or its earlier settlement).</summary>
    public static SettleInput SettleDefaults(CreditInfo c)
    {
        var already = c.IsPaid;
        var s = new SettleInput
        {
            PaymentDate = c.PaymentDate ?? DateTime.Today,
            PaymentType = already ? c.PaymentType!.Value : PaymentType.BankTransfer,
            VatDeduction = c.VatDeductionFlag == true,
            TaxDeduction = c.TaxDeductionFlag == true,
            OtherDeduction = c.OtherDeductionFlag == true,
            AccommodationDiscrepant = c.IsDeductedAccommodationAmountDiscrepant == true,
            FoodDiscrepant = c.IsDeductedFoodAmountDiscrepant == true,
            DeductedAccommodationAmount = c.IsDeductedAccommodationAmountDiscrepant == true ? c.DeductedAccommodationAmount : c.DefaultDeductedAccommodationAmount,
            DeductedFoodAmount = c.IsDeductedFoodAmountDiscrepant == true ? c.DeductedFoodAmount : c.DefaultDeductedFoodAmount,
            DeductedAccommodationVATPercent = c.DeductedAccommodationVATPercent ?? c.AccommodationVAT ?? 15,
            DeductedFoodVATPercent = c.DeductedFoodVATPercent ?? c.FoodVAT ?? 5,
            DeductedTaxAmount = c.DeductedTAXAmount ?? 0,
            OtherDeductionAmount = c.OtherDeductionAmount ?? 0,
            DeductionNoteCustomer = c.DeductionNoteCustomer,
            DeductionNoteGH = c.DeductionNoteGH,
            SendPaymentConfirmation = c.SendPaymentConfirmation ?? true,
        };
        s.PaidAmount = already ? c.PaidAmount : ExpectedPaid(c, s);
        return s;
    }

    /// <summary>Rule 9 helper: suggested TAX at a given percent of the total excluding VAT, whole taka.</summary>
    public static double SuggestTax(CreditInfo c, double percent) => Math.Round(c.TotalAmount * percent / 100.0, MidpointRounding.AwayFromZero);

    /// <summary>Rule 6/7 applied to popup input without touching the record.</summary>
    public static double ExpectedPaid(CreditInfo c, SettleInput s)
    {
        var preview = Apply(Clone(c), s);
        return preview.ExpectedPaidAmount;
    }

    public static CreditInfo Apply(CreditInfo c, SettleInput s)
    {
        c.PaymentDate = s.PaymentDate;
        c.PaymentType = s.PaymentType;
        c.VatDeductionFlag = s.VatDeduction;
        c.TaxDeductionFlag = s.TaxDeduction;
        c.OtherDeductionFlag = s.OtherDeduction;
        c.IsDeductedAccommodationAmountDiscrepant = s.AccommodationDiscrepant;
        c.IsDeductedFoodAmountDiscrepant = s.FoodDiscrepant;
        c.DeductedAccommodationAmount = s.AccommodationDiscrepant ? s.DeductedAccommodationAmount ?? 0 : c.DefaultDeductedAccommodationAmount;
        c.DeductedFoodAmount = s.FoodDiscrepant ? s.DeductedFoodAmount ?? 0 : c.DefaultDeductedFoodAmount;
        c.DeductedAccommodationVATPercent = s.DeductedAccommodationVATPercent;
        c.DeductedFoodVATPercent = s.DeductedFoodVATPercent;
        c.DeductedTAXAmount = s.TaxDeduction ? s.DeductedTaxAmount ?? 0 : 0;
        c.OtherDeductionAmount = s.OtherDeduction ? s.OtherDeductionAmount ?? 0 : 0;
        c.DeductionNoteCustomer = s.DeductionNoteCustomer;
        c.DeductionNoteGH = s.DeductionNoteGH;
        c.SettleWithDeduction = true;
        c.ChallanReceiveFlag = s.VatDeduction || s.TaxDeduction;
        c.SendPaymentConfirmation = s.SendPaymentConfirmation;
        c.PaidAmount = s.PaidAmount;
        return c;
    }

    private static CreditInfo Clone(CreditInfo c) => new()
    {
        AccommodationAmount = c.AccommodationAmount,
        AccommodationVAT = c.AccommodationVAT,
        VenueAndLogisticsAmount = c.VenueAndLogisticsAmount,
        VenueAndLogisticsVAT = c.VenueAndLogisticsVAT,
        FoodAmount = c.FoodAmount,
        FoodVAT = c.FoodVAT,
    };

    /// <summary>Rule 10: Settle with Deduction. Settle Date is stamped with the current time (rule 18).</summary>
    public async Task<CreditInfo> SettleAsync(int id, int? lockValue, SettleInput s)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var c = await db.CreditInfos.FirstAsync(x => x.Id == id);
        db.Entry(c).Property(e => e.OptimisticLockField).OriginalValue = lockValue;
        Apply(c, s);
        c.SettleDate = DateTime.Now;
        await db.SaveChangesAsync();
        return c;
    }

    /// <summary>Clears a settlement entered by mistake.</summary>
    public async Task UnsettleAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var c = await db.CreditInfos.FirstAsync(x => x.Id == id);
        c.PaymentType = PaymentType.None;
        c.PaymentDate = null;
        c.PaidAmount = 0;
        c.SettleWithDeduction = false;
        c.VatDeductionFlag = false;
        c.TaxDeductionFlag = false;
        c.OtherDeductionFlag = false;
        c.ChallanReceiveFlag = false;
        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var c = await db.CreditInfos.FirstAsync(x => x.Id == id);
        RdrsDbContext.SoftDelete(c);
        await db.SaveChangesAsync();
    }

    // ---- Challans ----

    /// <summary>Rule 13: a new challan defaults to the paid amount and the VAT or TAX deducted.</summary>
    public static ChallanInfo NewChallan(CreditInfo c, SettlementType type) => new()
    {
        CreditInfoId = c.Id,
        SettlementType = type,
        ChallanType = type == SettlementType.Vat ? ChallanType.Mushak_6_6 : ChallanType.TreasuryChallan,
        ChallanReceiveDate = DateTime.Now,
        Amount = c.PaidAmount,
        DeductedVat = type == SettlementType.Vat ? Money.Round(c.TotalDeductedVATAmount) : c.DeductedTAXAmount,
        ReturnToBeSubmittedMonth = DateTime.Today.ToString("MMMM-yyyy"),
        TaxPeriod = DateTime.Today.ToString("MMMM-yyyy"),
    };

    public async Task SaveChallanAsync(ChallanInfo input)
    {
        await using var db = await dbf.CreateDbContextAsync();
        input.TaxPeriod = input.ReturnToBeSubmittedMonth; // rule 14
        if (input.Id == 0)
        {
            input.CreditInfo = null;
            db.Challans.Add(input);
        }
        else
        {
            var e = await db.Challans.FirstAsync(x => x.Id == input.Id);
            db.Entry(e).Property(x => x.OptimisticLockField).OriginalValue = input.OptimisticLockField;
            var lockValue = e.OptimisticLockField;
            db.Entry(e).CurrentValues.SetValues(input);
            e.OptimisticLockField = lockValue;
        }
        await db.SaveChangesAsync();
        await RefreshChallanFlagAsync(db, input.CreditInfoId);
    }

    public async Task DeleteChallanAsync(int id)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var e = await db.Challans.FirstAsync(x => x.Id == id);
        RdrsDbContext.SoftDelete(e);
        await db.SaveChangesAsync();
    }

    private static async Task RefreshChallanFlagAsync(RdrsDbContext db, int? creditId)
    {
        if (creditId is null) return;
        var c = await db.CreditInfos.FirstAsync(x => x.Id == creditId);
        if (c.ChallanReceiveFlag != true)
        {
            c.ChallanReceiveFlag = true;
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Distinct return months (e.g. "June-2026") for the report month picker, newest first.</summary>
    public async Task<List<string>> ReturnMonthsAsync()
    {
        await using var db = await dbf.CreateDbContextAsync();
        var months = await db.Challans.Where(c => c.ReturnToBeSubmittedMonth != null && c.ReturnToBeSubmittedMonth != "")
            .Select(c => c.ReturnToBeSubmittedMonth!).Distinct().ToListAsync();
        return months.OrderByDescending(MonthSortKey).ToList();
    }

    public static DateTime MonthSortKey(string m) =>
        DateTime.TryParseExact(m.Trim(), "MMMM-yyyy", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
}
