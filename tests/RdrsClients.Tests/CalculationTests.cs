using RdrsClients.Web.Data;
using RdrsClients.Web.Services;

namespace RdrsClients.Tests;

/// <summary>Business rules checked against real records and the screenshots of the old app.</summary>
public class CalculationTests
{
    private static CreditInfo Bill(double accom, double venue, double food) => new()
    {
        AccommodationAmount = accom, AccommodationVAT = 15,
        VenueAndLogisticsAmount = venue, VenueAndLogisticsVAT = 15,
        FoodAmount = food, FoodVAT = 5,
        DeductedAccommodationVATPercent = 15, DeductedFoodVATPercent = 5,
    };

    [Fact]
    public void Totals_match_old_screenshot_abu_hena()
    {
        // Screenshot: Accommodation 13,914 -> VAT 2,087.10; Food 1,381 -> VAT 69.05; Grand total 17,451.15
        var c = Bill(13914, 0, 1381);
        Assert.Equal(2087.10, c.AccommodationVATAmount, 2);
        Assert.Equal(16001.10, c.AccommodationTotal, 2);
        Assert.Equal(69.05, c.FoodVATAmount, 2);
        Assert.Equal(15295, c.TotalAmount, 2);
        Assert.Equal(2156.15, c.TotalVAT, 2);
        Assert.Equal(17451.15, c.GrandTotal, 2);
    }

    [Fact]
    public void Totals_match_old_screenshot_mosharrof()
    {
        var c = Bill(16243.48, 0, 0);
        Assert.Equal(18680.00, c.GrandTotal, 2);
    }

    [Fact]
    public void Paid_amount_rule_matches_RDRS_GH_1579()
    {
        // VAT Live screenshot: grand total 17,550, paid 13,734.87 (VAT 15% and TAX 1,526 deducted)
        var c = Bill(15260.87, 0, 0);
        CreditInfoService.Apply(c, new SettleInput { VatDeduction = true, TaxDeduction = true, DeductedTaxAmount = 1526,
            DeductedAccommodationVATPercent = 15, DeductedFoodVATPercent = 5, PaymentType = PaymentType.BankTransfer });
        Assert.Equal(17550.00, c.GrandTotal, 2);
        Assert.Equal(2289.13, c.TotalDeductedVATAmount, 2);
        Assert.Equal(13734.87, c.ExpectedPaidAmount, 2);
    }

    [Fact]
    public void Deducted_accommodation_base_includes_venue_RDRS_GH_653()
    {
        var c = Bill(34782.64, 24869.55, 140357.25);
        CreditInfoService.Apply(c, new SettleInput { VatDeduction = true, TaxDeduction = true, DeductedTaxAmount = 10000.47,
            DeductedAccommodationVATPercent = 15, DeductedFoodVATPercent = 5 });
        Assert.Equal(59652.19, c.DeductedAccommodationAmount!.Value, 2);
        Assert.Equal(190008.97, c.ExpectedPaidAmount, 2);
    }

    [Fact]
    public void Discrepant_base_overrides_default()
    {
        var c = Bill(10000, 0, 0);
        CreditInfoService.Apply(c, new SettleInput { VatDeduction = true, AccommodationDiscrepant = true, DeductedAccommodationAmount = 8000,
            DeductedAccommodationVATPercent = 15, DeductedFoodVATPercent = 5 });
        Assert.Equal(1200, c.TotalDeductedVATAmount, 2);
        Assert.Equal(11500 - 1200, c.ExpectedPaidAmount, 2);
    }

    [Fact]
    public void No_vat_deduction_means_tax_only_RDRS_GH_638()
    {
        var c = Bill(8337.39, 0, 0);
        CreditInfoService.Apply(c, new SettleInput { VatDeduction = false, TaxDeduction = true, DeductedTaxAmount = 417,
            DeductedAccommodationVATPercent = 15, DeductedFoodVATPercent = 5 });
        Assert.Equal(9171.00, c.ExpectedPaidAmount, 2);
    }

    [Fact]
    public void Tax_suggestion_is_whole_taka()
    {
        Assert.Equal(1526, CreditInfoService.SuggestTax(Bill(15260.87, 0, 0), 10));
        Assert.Equal(417, CreditInfoService.SuggestTax(Bill(8337.39, 0, 0), 5));
    }

    [Fact]
    public void Bill_number_is_prefix_plus_id() => Assert.Equal("RDRS/GH/1579", CreditInfo.BillNumberFor(1579));

    [Fact]
    public void Validate_requires_old_mandatory_fields()
    {
        var errors = CreditInfoService.Validate(new CreditInfo());
        Assert.Contains(errors, e => e.Contains("Contact"));
        Assert.Contains(errors, e => e.Contains("Bill Submission"));
        Assert.Contains(errors, e => e.Contains("Bill Numbers"));
    }

    [Fact]
    public void Return_months_sort_newest_first()
    {
        var months = new[] { "June-2025", "November-2026", "2025-2026", "January-2026" };
        var sorted = months.OrderByDescending(CreditInfoService.MonthSortKey).ToArray();
        Assert.Equal(new[] { "November-2026", "January-2026", "June-2025", "2025-2026" }, sorted);
    }

    [Fact]
    public void Reminder_template_depends_on_list()
    {
        Assert.Equal(EmailTemplate.OutstandingReminder, EmailService.ReminderFor(CreditList.All));
        Assert.Equal(EmailTemplate.VatDocumentsReminder, EmailService.ReminderFor(CreditList.VatLive));
        Assert.Equal(EmailTemplate.TaxDocumentsReminder, EmailService.ReminderFor(CreditList.TaxLive));
        Assert.Null(EmailService.ReminderFor(CreditList.Paid));
    }

    [Fact]
    public void Old_xaf_password_hash_format_is_supported()
    {
        // XAF stored ASP.NET Identity V2 hashes (0x00 marker, 16-byte salt, 32-byte subkey).
        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.AspNetCore.Identity.PasswordHasherOptions
            { CompatibilityMode = Microsoft.AspNetCore.Identity.PasswordHasherCompatibilityMode.IdentityV2 }));
        var v2 = hasher.HashPassword(new AppUser(), "secret");
        Assert.Equal(49, Convert.FromBase64String(v2).Length);
        var modern = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>();
        Assert.Equal(Microsoft.AspNetCore.Identity.PasswordVerificationResult.SuccessRehashNeeded, modern.VerifyHashedPassword(new AppUser(), v2, "secret"));
    }

    [Fact]
    public void Pdf_report_renders_bangla_text_from_old_notes()
    {
        // Old deduction notes mix English and Bangla; the Monthly Tax PDF crashed without a Bengali font.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        ReportService.RegisterFonts(AppContext.BaseDirectory);
        var doc = new ReportDocument { Title = "Monthly Tax Report" };
        var section = new ReportSection { Columns = [new("Bill"), new("Note", 3)] };
        section.Rows.Add(["RDRS/GH/1", "Fo-200446 ( এই বিল তিনটার ভ্যাট & ঠ্যাক্স কাটা হয়েছে )"]);
        doc.Sections.Add(section);
        var pdf = ReportService.ToPdf(doc);
        Assert.True(pdf.Length > 1000);
    }
}
