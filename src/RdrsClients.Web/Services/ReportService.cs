using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

public enum ReportKind
{
    VatSales,
    ReceivedVatChallans,
    MonthlyTax,
}

public record ReportColumn(string Header, float Width = 1, bool Numeric = false);

public class ReportSection
{
    public string? Heading { get; init; }
    public required List<ReportColumn> Columns { get; init; }
    public List<object?[]> Rows { get; } = new();
    /// <summary>Optional totals row (same length as Columns; null cells left blank).</summary>
    public object?[]? Totals { get; set; }
}

public class ReportDocument
{
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public bool Landscape { get; init; } = true;
    public List<ReportSection> Sections { get; } = new();
}

/// <summary>The reports recovered from the old ReportDataV2 layouts, rendered to PDF (QuestPDF) and Excel (ClosedXML).</summary>
public class ReportService(IDbContextFactory<RdrsDbContext> dbf)
{
    public const string OrgName = "RDRS Guesthouse";

    public static string Title(ReportKind k) => k switch
    {
        ReportKind.VatSales => "Sales Report for VAT Return",
        ReportKind.ReceivedVatChallans => "Received Chalan Details for VAT",
        ReportKind.MonthlyTax => "Monthly Tax Report",
        _ => k.ToString(),
    };

    private static string D(DateTime? d) => d?.ToString("dd-MMM-yyyy") ?? "";

    public async Task<ReportDocument> BuildAsync(ReportKind kind, string month)
    {
        await using var db = await dbf.CreateDbContextAsync();
        var type = kind == ReportKind.MonthlyTax ? SettlementType.Tax : SettlementType.Vat;
        var challans = await db.Challans
            .Include(c => c.CreditInfo).ThenInclude(ci => ci!.Contact)
            .Where(c => c.ReturnToBeSubmittedMonth == month && c.SettlementType == type)
            .AsNoTracking()
            .ToListAsync();

        return kind switch
        {
            ReportKind.VatSales => VatSales(month, challans),
            ReportKind.ReceivedVatChallans => ReceivedVat(month, challans),
            ReportKind.MonthlyTax => MonthlyTax(month, challans),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>Old layout "Sales Report for VAT Return (Month &amp; Year)": one row per bill, grouped by settle date.</summary>
    public static ReportDocument VatSales(string month, List<ChallanInfo> challans)
    {
        var doc = new ReportDocument { Title = $"Sales Report for VAT Return ({month})", Subtitle = OrgName };
        var s = new ReportSection
        {
            Columns =
            [
                new("Date", 1.1f), new("Bill Summary No.", 1.2f), new("Company Name", 2.2f),
                new("Amount (Accommodation/Venue)", 1.3f, true), new("Amount (Food)", 1.1f, true), new("Total", 1.1f, true),
                new("VAT Accom.", 1f, true), new("VAT Food", 1f, true), new("Total VAT", 1f, true), new("Grand Total", 1.2f, true),
                new("Papers/Doc Received", 1.6f),
            ],
        };
        var bills = challans.Where(c => c.CreditInfo != null)
            .GroupBy(c => c.CreditInfo!.Id)
            .Select(g => (Credit: g.First().CreditInfo!, Docs: string.Join(", ", g.Select(x => x.ChallanType).Where(t => t != null).Distinct().Select(t => EnumText.Of(t!.Value)))))
            .OrderBy(x => x.Credit.SettleDate).ThenBy(x => x.Credit.Id)
            .ToList();
        foreach (var (c, docs) in bills)
            s.Rows.Add([D(c.SettleDate), c.BillSummaryNumber, c.CompanyName, c.DeductedAccommodationAmount ?? 0, c.DeductedFoodAmount ?? 0,
                c.TotalDeductedAmount, c.DeductedAccommodationVATAmount, c.DeductedFoodVATAmount, c.TotalDeductedVATAmount, c.DeductedGrandTotal, docs]);
        s.Totals = ["Total", null, $"{bills.Count} bills",
            bills.Sum(b => b.Credit.DeductedAccommodationAmount ?? 0), bills.Sum(b => b.Credit.DeductedFoodAmount ?? 0), bills.Sum(b => b.Credit.TotalDeductedAmount),
            bills.Sum(b => b.Credit.DeductedAccommodationVATAmount), bills.Sum(b => b.Credit.DeductedFoodVATAmount), bills.Sum(b => b.Credit.TotalDeductedVATAmount),
            bills.Sum(b => b.Credit.DeductedGrandTotal), null];
        doc.Sections.Add(s);
        return doc;
    }

    /// <summary>Old layout "Received Chalan Details for VAT" (Mushak 6.6) with the Coupon and Treasury sub-reports.</summary>
    public static ReportDocument ReceivedVat(string month, List<ChallanInfo> challans)
    {
        var doc = new ReportDocument { Title = $"Received Chalan Details for VAT ({month})", Subtitle = OrgName };
        IEnumerable<ChallanInfo> Of(ChallanType t) => challans.Where(c => c.ChallanType == t).OrderBy(c => c.ChallanReceiveDate);

        var m = new ReportSection
        {
            Heading = "Mushak 6.6",
            Columns = [new("Received", 1f), new("Buyer's BIN", 1.2f), new("Buyer's Name", 1.8f), new("Buyer's Address", 2f), new("Value", 1f, true),
                new("Deducted VAT", 1f, true), new("Challan No", 1.1f), new("Challan Date", 1f), new("Certificate No", 1.1f), new("Certificate Date", 1f)],
        };
        foreach (var c in Of(ChallanType.Mushak_6_6))
            m.Rows.Add([D(c.ChallanReceiveDate), c.BuyerBIN, c.BuyerName ?? c.CreditInfo?.CompanyName, c.BuyerAddress, c.Amount ?? 0, c.DeductedVat ?? 0,
                c.ChallanNumber, D(c.ChallanDate), c.CertificateNumber, D(c.CertificateDate)]);
        m.Totals = Sum(m, 4, 5);
        doc.Sections.Add(m);

        var coupon = new ReportSection
        {
            Heading = "Coupon",
            Columns = [new("Received", 1f), new("Company", 2f), new("Coupon No", 1.2f), new("Coupon Date", 1f), new("Total Value (Ex. VAT)", 1.2f, true), new("VAT", 1f, true), new("Note", 2f)],
        };
        foreach (var c in Of(ChallanType.Coupon))
            coupon.Rows.Add([D(c.ChallanReceiveDate), c.CreditInfo?.CompanyName, c.ChallanNumber, D(c.ChallanDate), c.Amount ?? 0, c.DeductedVat ?? 0, c.Note]);
        coupon.Totals = Sum(coupon, 4, 5);
        doc.Sections.Add(coupon);

        var tr = new ReportSection
        {
            Heading = "Treasury Challan",
            Columns = [new("Received", 1f), new("Company", 2f), new("Challan No", 1.2f), new("Bank Name", 1.4f), new("Branch Name", 1.2f), new("Date", 1f), new("Amount", 1f, true), new("Note", 1.6f)],
        };
        foreach (var c in Of(ChallanType.TreasuryChallan))
            tr.Rows.Add([D(c.ChallanReceiveDate), c.CreditInfo?.CompanyName, c.ChallanNumber, c.BankName, c.BranchName, D(c.ChallanDate), c.DeductedVat ?? 0, c.Note]);
        tr.Totals = Sum(tr, 6);
        doc.Sections.Add(tr);

        var tra = new ReportSection
        {
            Heading = "Treasury Challan with Attachments",
            Columns = [new("Received", 1f), new("Company", 1.8f), new("Challan No", 1.1f), new("Bank Name", 1.3f), new("Branch Name", 1.1f), new("Date", 1f),
                new("Amount", 1f, true), new("Total Paid", 1f), new("Page No.", 0.7f), new("Serial No.", 0.8f), new("Note", 1.3f)],
        };
        foreach (var c in Of(ChallanType.TreasuryChallanWithAttachment))
            tra.Rows.Add([D(c.ChallanReceiveDate), c.CreditInfo?.CompanyName, c.ChallanNumber, c.BankName, c.BranchName, D(c.ChallanDate),
                c.DeductedVat ?? 0, c.TotalPaidAmount, c.PageNumber?.ToString(), c.SerialNumber, c.Note]);
        tra.Totals = Sum(tra, 6);
        doc.Sections.Add(tra);

        var other = Of(ChallanType.Certificate).ToList();
        if (other.Count > 0)
        {
            var cs = new ReportSection
            {
                Heading = "Certificate",
                Columns = [new("Received", 1f), new("Company", 2f), new("Certificate No", 1.3f), new("Certificate Date", 1f), new("Amount", 1f, true), new("Deducted VAT", 1f, true), new("Note", 2f)],
            };
            foreach (var c in other)
                cs.Rows.Add([D(c.ChallanReceiveDate), c.CreditInfo?.CompanyName, c.CertificateNumber ?? c.ChallanNumber, D(c.CertificateDate ?? c.ChallanDate), c.Amount ?? 0, c.DeductedVat ?? 0, c.Note]);
            cs.Totals = Sum(cs, 4, 5);
            doc.Sections.Add(cs);
        }
        return doc;
    }

    /// <summary>Old layout "Monthly Tax Report".</summary>
    public static ReportDocument MonthlyTax(string month, List<ChallanInfo> challans)
    {
        var doc = new ReportDocument { Title = $"Monthly Tax Report ({month})", Subtitle = OrgName };
        var s = new ReportSection
        {
            Columns = [new("Received Date", 1f), new("Company Name", 2f), new("Bill Amount (Excluding VAT)", 1.2f, true), new("Tax Deducted Amount", 1.1f, true),
                new("Challan/Certificate Number", 1.4f), new("Bank Name", 1.3f), new("Branch Name", 1.1f), new("Challan/Certificate Date", 1.1f),
                new("Papers/Document Type", 1.3f), new("Remarks", 1.6f)],
        };
        foreach (var c in challans.OrderBy(c => c.ChallanReceiveDate))
            s.Rows.Add([D(c.ChallanReceiveDate), c.CreditInfo?.CompanyName, c.CreditInfo?.TotalAmount ?? 0, c.DeductedVat ?? 0,
                c.ChallanNumber ?? c.CertificateNumber, c.BankName, c.BranchName, D(c.ChallanDate ?? c.CertificateDate),
                c.ChallanType is { } t ? EnumText.Of(t) : "", c.CreditInfo?.DeductionNoteGH]);
        s.Totals = Sum(s, 2, 3);
        doc.Sections.Add(s);
        return doc;
    }

    /// <summary>
    /// Address lines for the contact letter, in the old report's order. AsTyped marks the
    /// lines of a field typed on several lines: they print exactly as typed.
    /// </summary>
    public static List<(string Text, bool AsTyped)> ContactLetterLines(Contact c) =>
        new[] { c.Name, c.Designation, c.CompanyName, c.Address, c.Email, c.Phone }
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .SelectMany(l => l!.Contains('\n')
                ? l.Split('\n').Select(x => (Text: x.Trim(), AsTyped: true))
                : [(Text: l.Trim(), AsTyped: false)])
            .Where(l => l.Text.Length > 0).ToList();

    /// <summary>
    /// Contact letter, laid out like the old XAF "Contact Details" report: A4 landscape,
    /// "To," first, then the address lines, all left-aligned in 18pt bold.
    /// </summary>
    public static byte[] ContactLetterPdf(Contact c)
    {
        var lines = ContactLetterLines(c);
        return Document.Create(d => d.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(72);
            page.DefaultTextStyle(x => x.FontSize(18).Bold().FontFamily("Lato", BengaliFont));
            page.Content().AlignLeft().Column(col =>
            {
                col.Spacing(4);
                col.Item().PaddingBottom(6).Text("To,");
                foreach (var (text, asTyped) in lines)
                {
                    if (asTyped)
                        col.Item().Text(text); // typed on its own line: print it as it is
                    else
                        // Keep a long single line to 5 inches so it wraps instead of running
                        // to the paper's edge (customer feedback, 21-Dec-2026).
                        col.Item().MaxWidth(360).Text(NoWidow(text));
                }
            });
        })).GeneratePdf();
    }

    /// <summary>
    /// Keeps a wrapped line tidy: it never ends with one word on its own (a "widow"),
    /// and it never breaks inside "Dhaka-1212" or "R/A". The last two words are joined
    /// with a non-breaking space, unless together they are too long for one line.
    /// </summary>
    internal static string NoWidow(string line)
    {
        line = Regex.Replace(line, @"\s+", " ").Trim();
        // "Banani,Dhaka" -> "Banani, Dhaka", so the line can wrap at the comma.
        line = Regex.Replace(line, @",(?=\p{L})", ", ");
        // An invisible word joiner after "-" or "/" between characters stops a break there.
        line = Regex.Replace(line, @"(?<=\S)([-/])(?=\S)", "$1\u2060");
        var i = line.LastIndexOf(' ');
        if (i <= 0) return line;
        var j = line.LastIndexOf(' ', i - 1);
        // Only join them when the pair clearly fits on one line (the block is 20em wide);
        // otherwise a long pair would be cut in the middle of a word.
        if (EstimateEm(line[(j + 1)..]) > 17) return line;
        var tail = line[(j + 1)..i] + '\u00A0' + line[(i + 1)..];
        tail = Regex.Replace(tail, @"([-/.,|])(?=.)", "$1\u2060");
        return line[..(j + 1)] + tail;
    }

    /// <summary>Rough width of bold Lato text, in em.</summary>
    private static double EstimateEm(string text) => text.Sum(ch =>
        ch == '\u2060' ? 0 : char.IsWhiteSpace(ch) ? 0.25 : char.IsUpper(ch) ? 0.68
        : char.IsLower(ch) ? 0.54 : char.IsDigit(ch) ? 0.58 : 0.35);

    private static object?[] Sum(ReportSection s, params int[] cols)
    {
        var t = new object?[s.Columns.Count];
        t[0] = "Total";
        foreach (var i in cols)
            t[i] = s.Rows.Sum(r => r[i] is double d ? d : 0);
        return t;
    }

    // ---- Renderers ----

    private static string Cell(object? v) => v switch
    {
        null => "",
        double d => Money.Fmt(d),
        DateTime dt => D(dt),
        _ => v.ToString() ?? "",
    };

    /// <summary>Bengali fallback font: notes in the old data contain Bangla text.</summary>
    public const string BengaliFont = "Noto Sans Bengali";

    public static void RegisterFonts(string baseDir)
    {
        var dir = Path.Combine(baseDir, "Fonts");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*.ttf"))
        {
            using var s = File.OpenRead(f);
            QuestPDF.Drawing.FontManager.RegisterFontFromStream(s);
        }
    }

    public static byte[] ToPdf(ReportDocument r)
    {
        var printed = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt");
        return Document.Create(container => container.Page(page =>
        {
            page.Size(r.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Lato", BengaliFont));
            page.Header().Column(col =>
            {
                if (r.Subtitle != null) col.Item().AlignCenter().Text(r.Subtitle).FontSize(12).SemiBold();
                col.Item().AlignCenter().Text(r.Title).FontSize(14).Bold();
                col.Item().PaddingBottom(6);
            });
            // Keep the block narrow (5 inches) so a long address wraps onto the next line
            // instead of running to the paper's edge (customer feedback, 21-Dec-2026).
            page.Content().AlignLeft().MaxWidth(360).Column(col =>
            {
                foreach (var s in r.Sections)
                {
                    if (s.Heading != null)
                        col.Item().PaddingTop(8).PaddingBottom(3).Text(s.Heading).FontSize(10.5f).Bold();
                    if (s.Columns.Count == 1 && string.IsNullOrEmpty(s.Columns[0].Header))
                    {
                        foreach (var row in s.Rows) col.Item().Text(Cell(row[0])).FontSize(11);
                        continue;
                    }
                    if (s.Rows.Count == 0)
                    {
                        col.Item().Text("No records for this month.").Italic().FontColor(Colors.Grey.Darken1);
                        continue;
                    }
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { foreach (var c in s.Columns) cd.RelativeColumn(c.Width); });
                        t.Header(h =>
                        {
                            foreach (var c in s.Columns)
                                h.Cell().Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Medium).Padding(3)
                                    .Element(e => c.Numeric ? e.AlignRight() : e).Text(c.Header).SemiBold();
                        });
                        foreach (var row in s.Rows)
                            for (var i = 0; i < s.Columns.Count; i++)
                                t.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3)
                                    .Element(e => s.Columns[i].Numeric ? e.AlignRight() : e).Text(Cell(row[i]));
                        if (s.Totals != null)
                            for (var i = 0; i < s.Columns.Count; i++)
                                t.Cell().Background(Colors.Grey.Lighten4).Border(0.5f).BorderColor(Colors.Grey.Medium).Padding(3)
                                    .Element(e => s.Columns[i].Numeric ? e.AlignRight() : e).Text(Cell(s.Totals[i])).SemiBold();
                    });
                }
            });
            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"Printed {printed}").FontColor(Colors.Grey.Darken1);
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    public static byte[] ToExcel(ReportDocument r)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Report");
        var rowNo = 1;
        ws.Cell(rowNo++, 1).SetValue(r.Title).Style.Font.SetBold().Font.SetFontSize(14);
        if (r.Subtitle != null) ws.Cell(rowNo++, 1).SetValue(r.Subtitle);
        rowNo++;
        foreach (var s in r.Sections)
        {
            if (s.Heading != null)
                ws.Cell(rowNo++, 1).SetValue(s.Heading).Style.Font.SetBold().Font.SetFontSize(12);
            for (var i = 0; i < s.Columns.Count; i++)
            {
                var c = ws.Cell(rowNo, i + 1);
                c.SetValue(s.Columns[i].Header);
                c.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.LightGray);
            }
            rowNo++;
            foreach (var row in s.Rows.Concat(s.Totals is null ? [] : [s.Totals]))
            {
                for (var i = 0; i < s.Columns.Count; i++)
                {
                    var c = ws.Cell(rowNo, i + 1);
                    switch (row[i])
                    {
                        case double d: c.SetValue(d); c.Style.NumberFormat.Format = "#,##0.00"; break;
                        case DateTime dt: c.SetValue(dt); c.Style.DateFormat.Format = "dd-MMM-yyyy"; break;
                        case null: break;
                        default: c.SetValue(row[i]!.ToString()); break;
                    }
                }
                if (ReferenceEquals(row, s.Totals)) ws.Row(rowNo).Style.Font.SetBold();
                rowNo++;
            }
            rowNo++;
        }
        ws.Columns().AdjustToContents(1, rowNo, 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---- List exports ("Export to" on the lists) ----

    private static string WithNote(string? note) => note is null ? OrgName : $"{OrgName} - {note}";

    public static ReportDocument CreditListDocument(CreditList list, IEnumerable<CreditInfo> items, string? note = null)
    {
        var doc = new ReportDocument { Title = CreditInfoService.Title(list), Subtitle = WithNote(note) };
        var s = new ReportSection
        {
            Columns = [new("Bill Summary No.", 1.1f), new("Contact Person", 1.6f), new("Company Name", 1.8f), new("Phone", 1f), new("Bill Submission", 1f),
                new("Bill Numbers", 1.4f), new("Total", 1f, true), new("Total VAT", 1f, true), new("Grand Total", 1f, true),
                new("Settle Date", 1f), new("Payment Date", 1f), new("Payment Type", 1f), new("Paid Amount", 1f, true),
                new("Deducted VAT", 1f, true), new("Deducted TAX", 1f, true), new("Note", 1.6f)],
        };
        foreach (var c in items)
            s.Rows.Add([c.BillSummaryNumber, c.ContactName, c.CompanyName, c.PhoneNumber, c.BillSubmissionDate, c.BillNumbers,
                c.TotalAmount, c.TotalVAT, c.GrandTotal, c.IsPaid ? c.SettleDate : null, c.PaymentDate,
                c.IsPaid ? EnumText.Of(c.PaymentType!.Value) : "", c.PaidAmount ?? 0, c.TotalDeductedVATAmount, c.EffectiveDeductedTax, c.NoteCustomer]);
        doc.Sections.Add(s);
        return doc;
    }

    public static ReportDocument ContactListDocument(IEnumerable<Contact> items, string? note = null)
    {
        var doc = new ReportDocument { Title = "Contacts", Subtitle = WithNote(note) };
        var s = new ReportSection
        {
            Columns = [new("Name", 1.4f), new("Designation", 1.3f), new("Company Name", 1.8f), new("Phone", 1f), new("Email", 1.8f),
                new("Address", 2f), new("Communication Reason", 1.4f), new("Responsible Person", 1.1f)],
        };
        foreach (var c in items)
            s.Rows.Add([c.Name, c.Designation, c.CompanyName, c.Phone, c.Email, c.Address, c.CommunicationReason, c.ResponsiblePerson]);
        doc.Sections.Add(s);
        return doc;
    }

    public static ReportDocument EmailListDocument(IEnumerable<EmailNotification> items, string? note = null)
    {
        var doc = new ReportDocument { Title = "Email Notification", Subtitle = WithNote(note) };
        var s = new ReportSection
        {
            Columns = [new("Credit Info", 1.1f), new("Subject", 2.6f), new("Send Date", 1.2f), new("Recipient", 1.8f), new("Sender", 1.4f), new("Status", 0.7f)],
        };
        foreach (var e in items)
            s.Rows.Add([e.CreditInfo?.BillSummaryNumber, e.EmailSubject, e.SendDate?.ToString("dd-MMM-yyyy hh:mm tt"), e.RecipientEmail, e.SenderEmail, e.Status?.ToString()]);
        doc.Sections.Add(s);
        return doc;
    }
}
