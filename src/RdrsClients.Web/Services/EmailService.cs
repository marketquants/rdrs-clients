using System.Net;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using RdrsClients.Web.Data;

namespace RdrsClients.Web.Services;

public class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    /// <summary>Auto, None, SslOnConnect, StartTls, StartTlsWhenAvailable.</summary>
    public string Security { get; set; } = "Auto";
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "RDRS Guesthouse";
    /// <summary>Address shown in the outstanding-balance template ("contact us directly at ...").</summary>
    public string? ContactEmail { get; set; }
    /// <summary>When set, every email goes to this address instead of the client (for testing).</summary>
    public string? RedirectAllTo { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}

public enum EmailTemplate
{
    OutstandingReminder,
    VatDocumentsReminder,
    TaxDocumentsReminder,
    PaymentConfirmation,
}

public record EmailResult(int CreditInfoId, string? BillNumber, bool Ok, string Message);

/// <summary>Sends the 4 emails recovered from the old database and logs each in EmailNotification (rules 15-17).</summary>
public class EmailService(IDbContextFactory<RdrsDbContext> dbf, IOptionsMonitor<SmtpOptions> smtp, IWebHostEnvironment env, ILogger<EmailService> logger)
{
    public bool IsConfigured => smtp.CurrentValue.IsConfigured;

    public static string Subject(EmailTemplate t) => t switch
    {
        EmailTemplate.OutstandingReminder => "Friendly Reminder: Outstanding Balance for your stay/event at RDRS Guesthouse.",
        EmailTemplate.VatDocumentsReminder => "Reminder of VAT deducted documents.",
        EmailTemplate.TaxDocumentsReminder => "Reminder of TAX deducted documents",
        EmailTemplate.PaymentConfirmation => "Payment Confirmation of RDRS Guesthouse Rangpur.",
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    /// <summary>Which reminder a list sends (rule 15).</summary>
    public static EmailTemplate? ReminderFor(CreditList list) => list switch
    {
        CreditList.All or CreditList.Unpaid => EmailTemplate.OutstandingReminder,
        CreditList.VatLive => EmailTemplate.VatDocumentsReminder,
        CreditList.TaxLive => EmailTemplate.TaxDocumentsReminder,
        _ => null,
    };

    public static string Label(EmailTemplate t) => t switch
    {
        EmailTemplate.OutstandingReminder => "Outstanding balance reminder",
        EmailTemplate.VatDocumentsReminder => "VAT documents reminder",
        EmailTemplate.TaxDocumentsReminder => "TAX documents reminder",
        EmailTemplate.PaymentConfirmation => "Payment confirmation",
        _ => t.ToString(),
    };

    private static string D(DateTime? d) => d?.ToString("dd-MMM-yyyy") ?? "";
    private static string M(double? v) => Money.Fmt(v ?? 0);

    /// <summary>Rows of the details table, in the same order as the old emails.</summary>
    public static List<(string, string)> Rows(EmailTemplate t, CreditInfo c)
    {
        var rows = new List<(string, string)> { ("Bill Submission Date", D(c.BillSubmissionDate)) };
        if (t == EmailTemplate.OutstandingReminder)
        {
            rows.Add(("Event/Check-Out Date", D(c.EventCheckOutDate)));
            rows.Add(("Bill Summary/Ref Number", c.BillSummaryNumber ?? ""));
            rows.Add(("Mushak 6.3/Bill Number", c.BillNumbers ?? ""));
            rows.Add(("Total Bill Amount", M(c.TotalAmount)));
            rows.Add(("Total VAT Amount", M(c.TotalVAT)));
            rows.Add(("Grand Total", M(c.GrandTotal)));
            rows.Add(("Note", c.NoteCustomer ?? ""));
            return rows;
        }

        rows.Add(("Bill Summary/Ref Number", c.BillSummaryNumber ?? ""));
        rows.Add(("Mushak 6.3/Bill Number", c.BillNumbers ?? ""));
        rows.Add(("Settle Date", D(c.SettleDate)));
        rows.Add(("Payment Date", D(c.PaymentDate)));
        rows.Add(("Paid Amount", M(c.PaidAmount)));
        rows.Add(("Payment Method", c.PaymentType?.ToString() ?? ""));
        rows.Add(("Total Bill Amount", M(c.TotalAmount)));
        if (t == EmailTemplate.VatDocumentsReminder)
            rows.Add(("Deducted VAT Amount", M(c.TotalDeductedVATAmount)));
        else if (t == EmailTemplate.TaxDocumentsReminder)
            rows.Add(("Deducted TAX Amount", M(c.DeductedTAXAmount)));
        else
        {
            rows.Add(("Deducted VAT Amount", M(c.TotalDeductedVATAmount)));
            rows.Add(("Deducted Tax Amount", M(c.DeductedTAXAmount)));
        }
        rows.Add(("Note", c.NoteCustomer ?? ""));
        return rows;
    }

    public string RenderBody(EmailTemplate t, CreditInfo c)
    {
        var path = Path.Combine(env.ContentRootPath, "Templates", "Emails", t + ".html");
        var html = File.ReadAllText(path);
        var rows = string.Join("\n", Rows(t, c).Select(r =>
            $"          <tr>\n            <th>{WebUtility.HtmlEncode(r.Item1)}</th>\n            <td>{WebUtility.HtmlEncode(r.Item2)}</td>\n          </tr>"));
        return html
            .Replace("{{Salutation}}", WebUtility.HtmlEncode(c.Contact?.Salutation ?? ""))
            .Replace("{{Rows}}", rows)
            .Replace("{{ContactEmail}}", WebUtility.HtmlEncode(smtp.CurrentValue.ContactEmail ?? smtp.CurrentValue.FromAddress ?? ""))
            .Replace("{{Year}}", DateTime.Today.Year.ToString());
    }

    public async Task<List<EmailResult>> SendAsync(EmailTemplate t, IEnumerable<int> creditInfoIds)
    {
        var results = new List<EmailResult>();
        await using var db = await dbf.CreateDbContextAsync();
        var ids = creditInfoIds.Distinct().ToList();
        var credits = await db.CreditInfos.Include(c => c.Contact).Where(c => ids.Contains(c.Id)).ToListAsync();
        var o = smtp.CurrentValue;

        SmtpClient? client = null;
        try
        {
            foreach (var c in credits)
            {
                var to = o.RedirectAllTo is { Length: > 0 } ? o.RedirectAllTo : c.Contact?.Email;
                var log = new EmailNotification
                {
                    CreditInfoId = c.Id,
                    SendDate = DateTime.Now,
                    RecipientEmail = c.Contact?.Email,
                    SenderEmail = o.FromAddress,
                    EmailSubject = Subject(t),
                    EmailType = t == EmailTemplate.PaymentConfirmation ? EmailType.PaymentConfirmation : EmailType.Reminder,
                };

                if (string.IsNullOrWhiteSpace(to))
                {
                    results.Add(new(c.Id, c.BillSummaryNumber, false, "The contact has no email address."));
                    continue;
                }
                if (!o.IsConfigured)
                {
                    results.Add(new(c.Id, c.BillSummaryNumber, false, "Email (SMTP) is not set up yet."));
                    continue;
                }

                log.RecipientEmail = to;
                log.EmailBody = RenderBody(t, c);
                try
                {
                    var msg = new MimeMessage();
                    msg.From.Add(new MailboxAddress(o.FromName, o.FromAddress!));
                    foreach (var addr in to.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        msg.To.Add(MailboxAddress.Parse(addr));
                    msg.Subject = log.EmailSubject;
                    msg.Body = new BodyBuilder { HtmlBody = log.EmailBody }.ToMessageBody();

                    client ??= await ConnectAsync(o);
                    await client.SendAsync(new SendRequest(msg));
                    log.Status = EmailStatus.Sent;
                    results.Add(new(c.Id, c.BillSummaryNumber, true, $"Sent to {to}"));
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Email to credit info {Id} failed", c.Id);
                    log.Status = EmailStatus.Failed;
                    log.Description = "Failure sending mail. " + ex.Message;
                    results.Add(new(c.Id, c.BillSummaryNumber, false, ex.Message));
                    if (client is { IsConnected: false }) { client.Dispose(); client = null; }
                }
                db.Emails.Add(log);
            }
            await db.SaveChangesAsync();
        }
        finally
        {
            if (client is not null)
            {
                if (client.IsConnected) await client.DisconnectAsync(true);
                client.Dispose();
            }
        }
        return results;
    }

    /// <summary>
    /// Sends a short test message to one address (ignores RedirectAllTo), so administrators can check the
    /// mail settings without emailing a client. Returns the server's error text when it fails.
    /// </summary>
    public async Task<(bool Ok, string Message)> SendTestAsync(string to)
    {
        var o = smtp.CurrentValue;
        if (!o.IsConfigured) return (false, "Email is not set up yet: the Smtp section in appsettings.Production.json is empty.");
        try
        {
            var msg = new MimeMessage();
            msg.From.Add(new MailboxAddress(o.FromName, o.FromAddress!));
            msg.To.Add(MailboxAddress.Parse(to.Trim()));
            msg.Subject = "RDRS Clients test email";
            msg.Body = new BodyBuilder
            {
                HtmlBody = $"<p>This is a test email from RDRS Clients.</p><p>If you can read this, sending through <b>{System.Net.WebUtility.HtmlEncode(o.Host)}</b> " +
                           $"from <b>{System.Net.WebUtility.HtmlEncode(o.FromAddress)}</b> works.</p><p>Sent {DateTime.Now:dd-MMM-yyyy hh:mm tt}.</p>",
            }.ToMessageBody();
            using var client = await ConnectAsync(o);
            await client.SendAsync(msg);
            await client.DisconnectAsync(true);
            return (true, $"Test email sent to {to.Trim()} from {o.FromAddress}.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Test email failed");
            return (false, ex.Message);
        }
    }

    private static async Task<SmtpClient> ConnectAsync(SmtpOptions o)
    {
        var client = new SmtpClient();
        var sec = Enum.TryParse<SecureSocketOptions>(o.Security, true, out var s) ? s : SecureSocketOptions.Auto;
        await client.ConnectAsync(o.Host!, o.Port, sec);
        if (!string.IsNullOrEmpty(o.UserName))
            await client.AuthenticateAsync(o.UserName, o.Password ?? "");
        return client;
    }
}
