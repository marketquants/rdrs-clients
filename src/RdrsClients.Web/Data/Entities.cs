using System.ComponentModel.DataAnnotations.Schema;

namespace RdrsClients.Web.Data;

/// <summary>Columns every old XAF/XPO table has.</summary>
public abstract class XpoEntity
{
    /// <summary>XPO concurrency counter; incremented on every save.</summary>
    public int? OptimisticLockField { get; set; }

    /// <summary>XPO soft delete marker. Non-null = deleted.</summary>
    public int? GCRecord { get; set; }
}

/// <summary>Table RDRSContact.</summary>
public class Contact : XpoEntity
{
    public int Id { get; set; }
    public string? CompanyName { get; set; }
    public string? Name { get; set; }
    public string? Designation { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? CommunicationReason { get; set; }
    public string? OtherInfo { get; set; }
    public string? Instruction { get; set; }
    public ContactTitle? Title { get; set; }
    public string? ResponsiblePerson { get; set; }

    public List<CreditInfo> CreditInfos { get; set; } = new();

    /// <summary>How the old lookup showed a contact: "Name-Company-Phone".</summary>
    [NotMapped]
    public string DisplayName => string.Join("-", new[] { Name, CompanyName, Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));

    [NotMapped]
    public string Salutation => $"{EnumText.Of(Title)} {Name}".Trim();
}

/// <summary>Table CreditInfo: one credit bill.</summary>
public class CreditInfo : XpoEntity
{
    public const string BillNumberPrefix = "RDRS/GH/";

    public int Id { get; set; }
    public string? BillSummaryNumber { get; set; }
    public bool? ChallanReceiveFlag { get; set; }
    public Guid? OwnerId { get; set; }
    public AppUser? Owner { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    public DateTime? BillSubmissionDate { get; set; }
    public string? BillNumbers { get; set; }
    public DateTime? EventCheckOutDate { get; set; }

    public double? AccommodationAmount { get; set; }
    public double? AccommodationVAT { get; set; }   // percent
    public double? VenueAndLogisticsAmount { get; set; }
    public double? VenueAndLogisticsVAT { get; set; } // percent
    public double? FoodAmount { get; set; }
    public double? FoodVAT { get; set; }            // percent

    public string? NoteCustomer { get; set; }
    public string? NoteGH { get; set; }

    public DateTime? SettleDate { get; set; }
    public DateTime? PaymentDate { get; set; }
    public double? PaidAmount { get; set; }
    public PaymentType? PaymentType { get; set; }

    public double? DeductedAccommodationVATPercent { get; set; }
    public bool? IsDeductedAccommodationAmountDiscrepant { get; set; }
    public double? DeductedFoodVATPercent { get; set; }
    public bool? IsDeductedFoodAmountDiscrepant { get; set; }
    public double? DeductedAccommodationAmount { get; set; }
    public double? DeductedFoodAmount { get; set; }
    public double? DeductedTAXAmount { get; set; }
    public double? OtherDeductionAmount { get; set; }
    public string? DeductionNoteCustomer { get; set; }
    public string? DeductionNoteGH { get; set; }
    public bool? SettleWithDeduction { get; set; }
    public bool? VatDeductionFlag { get; set; }
    public bool? TaxDeductionFlag { get; set; }
    public bool? OtherDeductionFlag { get; set; }
    public bool? SendPaymentConfirmation { get; set; }

    public List<ChallanInfo> Challans { get; set; } = new();
    public List<EmailNotification> Emails { get; set; } = new();

    // ---- Calculated (rules 1, 6, 7 in the plan) ----

    [NotMapped] public double AccommodationVATAmount => Money.Pct(AccommodationAmount, AccommodationVAT);
    [NotMapped] public double VenueAndLogisticsVATAmount => Money.Pct(VenueAndLogisticsAmount, VenueAndLogisticsVAT);
    [NotMapped] public double FoodVATAmount => Money.Pct(FoodAmount, FoodVAT);

    [NotMapped] public double AccommodationTotal => (AccommodationAmount ?? 0) + AccommodationVATAmount;
    [NotMapped] public double VenueAndLogisticsTotal => (VenueAndLogisticsAmount ?? 0) + VenueAndLogisticsVATAmount;
    [NotMapped] public double FoodTotal => (FoodAmount ?? 0) + FoodVATAmount;

    /// <summary>Total bill amount excluding VAT.</summary>
    [NotMapped] public double TotalAmount => (AccommodationAmount ?? 0) + (VenueAndLogisticsAmount ?? 0) + (FoodAmount ?? 0);
    [NotMapped] public double TotalVAT => AccommodationVATAmount + VenueAndLogisticsVATAmount + FoodVATAmount;
    [NotMapped] public double GrandTotal => TotalAmount + TotalVAT;

    /// <summary>Base the client deducted accommodation VAT on: accommodation + venue unless marked discrepant.</summary>
    [NotMapped] public double DefaultDeductedAccommodationAmount => (AccommodationAmount ?? 0) + (VenueAndLogisticsAmount ?? 0);
    [NotMapped] public double DefaultDeductedFoodAmount => FoodAmount ?? 0;

    [NotMapped] public double DeductedAccommodationVATAmount =>
        VatDeductionFlag == true ? Money.Pct(DeductedAccommodationAmount, DeductedAccommodationVATPercent) : 0;
    [NotMapped] public double DeductedFoodVATAmount =>
        VatDeductionFlag == true ? Money.Pct(DeductedFoodAmount, DeductedFoodVATPercent) : 0;
    [NotMapped] public double TotalDeductedVATAmount => DeductedAccommodationVATAmount + DeductedFoodVATAmount;

    /// <summary>Deducted base excluding VAT (used by the VAT sales report).</summary>
    [NotMapped] public double TotalDeductedAmount => (DeductedAccommodationAmount ?? 0) + (DeductedFoodAmount ?? 0);
    [NotMapped] public double DeductedGrandTotal => TotalDeductedAmount + TotalDeductedVATAmount;

    [NotMapped] public double EffectiveDeductedTax => TaxDeductionFlag == true ? DeductedTAXAmount ?? 0 : 0;
    [NotMapped] public double EffectiveOtherDeduction => OtherDeductionFlag == true ? OtherDeductionAmount ?? 0 : 0;

    /// <summary>Grand total minus every deduction: what the client should have paid.</summary>
    [NotMapped] public double ExpectedPaidAmount => Money.Round(GrandTotal - TotalDeductedVATAmount - EffectiveDeductedTax - EffectiveOtherDeduction);

    [NotMapped] public bool IsPaid => PaymentType is not null && PaymentType != Data.PaymentType.None;

    [NotMapped] public string ContactName => Contact?.Name ?? "";
    [NotMapped] public string CompanyName => Contact?.CompanyName ?? "";
    [NotMapped] public string PhoneNumber => Contact?.Phone ?? "";
    [NotMapped] public string EmailAddress => Contact?.Email ?? "";

    [NotMapped] public DateTime? LastReminderSent =>
        Emails.Where(e => e.GCRecord == null && e.EmailType == Data.EmailType.Reminder && e.Status == EmailStatus.Sent)
              .Max(e => e.SendDate);

    [NotMapped] public bool PaymentConfirmationSent =>
        Emails.Any(e => e.GCRecord == null && e.EmailType == Data.EmailType.PaymentConfirmation && e.Status == EmailStatus.Sent);

    public static string BillNumberFor(int id) => BillNumberPrefix + id;
}

/// <summary>Table ChallanInfo: a VAT or TAX deduction document received from the client.</summary>
public class ChallanInfo : XpoEntity
{
    public int Id { get; set; }
    public int? CreditInfoId { get; set; }
    public CreditInfo? CreditInfo { get; set; }
    public SettlementType? SettlementType { get; set; }
    public DateTime? ChallanReceiveDate { get; set; }
    public ChallanType? ChallanType { get; set; }
    public string? BuyerBIN { get; set; }
    public string? BuyerName { get; set; }
    public string? BuyerAddress { get; set; }
    public double? Amount { get; set; }
    public double? DeductedVat { get; set; }
    public string? ChallanNumber { get; set; }
    public DateTime? ChallanDate { get; set; }
    public string? CertificateNumber { get; set; }
    public DateTime? CertificateDate { get; set; }
    public string? Note { get; set; }
    public string? BankName { get; set; }
    public string? BranchName { get; set; }
    public string? TotalPaidAmount { get; set; }
    public int? PageNumber { get; set; }
    public string? SerialNumber { get; set; }
    public double? AmountOfTaxDeduction { get; set; }
    public DateTime? DateOfPayment { get; set; }
    public double? TotalAmountInChallan { get; set; }
    public double? AmountRelationToThisCertificate { get; set; }
    public string? Remarks { get; set; }
    public string? ReturnToBeSubmittedMonth { get; set; }
    public string? TaxPeriod { get; set; }

    public ChallanInfo Copy()
    {
        var c = (ChallanInfo)MemberwiseClone();
        c.CreditInfo = null;
        return c;
    }
}

/// <summary>Table EmailNotification: log of every email sent.</summary>
public class EmailNotification : XpoEntity
{
    public int Id { get; set; }
    public DateTime? SendDate { get; set; }
    public string? RecipientEmail { get; set; }
    public string? SenderEmail { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailBody { get; set; }
    public int? CreditInfoId { get; set; }
    public CreditInfo? CreditInfo { get; set; }
    public EmailType? EmailType { get; set; }
    public EmailStatus? Status { get; set; }
    public string? Description { get; set; }
}

/// <summary>Table VATInfo: A = 15%, B = 5%, C = 20%.</summary>
public class VatRate : XpoEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public double? Percent { get; set; }
}

/// <summary>Table PermissionPolicyUser (kept so CreditInfo.Owner keeps its foreign key).</summary>
public class AppUser : XpoEntity
{
    public Guid Id { get; set; }
    public string? UserName { get; set; }
    /// <summary>ASP.NET Identity password hash. Old XAF hashes use the same V2 format and still verify.</summary>
    public string? StoredPassword { get; set; }
    public bool? ChangePasswordOnFirstLogon { get; set; }
    public bool? IsActive { get; set; }
    public int? ObjectType { get; set; }
    public List<UserRole> UserRoles { get; set; } = new();

    [NotMapped] public bool IsAdmin => UserRoles.Any(r => r.Role?.IsAdministrative == true);
}

/// <summary>Table PermissionPolicyUserUsers_PermissionPolicyRoleRoles.</summary>
public class UserRole
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public AppUser? User { get; set; }
    public Guid? RoleId { get; set; }
    public AppRole? Role { get; set; }
    public int? OptimisticLockField { get; set; }
}

/// <summary>Table PermissionPolicyRole.</summary>
public class AppRole : XpoEntity
{
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public bool? IsAdministrative { get; set; }
}

public static class Money
{
    public static double Round(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static double Pct(double? amount, double? percent) => Round((amount ?? 0) * (percent ?? 0) / 100.0);
    public static string Fmt(double? v) => v is null ? "" : v.Value.ToString("#,##0.00");
}
