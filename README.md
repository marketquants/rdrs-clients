# RDRS Clients

Credit, VAT and TAX tracking for RDRS Guesthouse, Rangpur. Rebuild of the lost DevExpress XAF app on the
**existing database, unchanged**.

- .NET 10, Blazor Server, MudBlazor (MIT)
- EF Core on SQL Server, mapped onto the old XAF tables (soft delete via `GCRecord`, optimistic locking via `OptimisticLockField`)
- Cookie forms login on the old `PermissionPolicyUser` table (old XAF password hashes still verify)
- Reports: QuestPDF (PDF), ClosedXML (Excel). Email: MailKit (SMTP)

## Screens

| Menu | Screens |
| --- | --- |
| Credit Info | New Credit Info, All Credit Info List, Unpaid, Paid Listing, Email Notification |
| Contacts | Contacts, New Contact (with contact letter) |
| VAT & TAX | VAT Live, TAX Live, VAT Settle, TAX Settle |
| Reports | Sales Report for VAT Return, Received Chalan Details for VAT, Monthly Tax Report (PDF + Excel, by return month) |
| Security | Users and passwords (administrators only) |

## Business rules

The rules were recovered from the database and screenshots and are tested in `tests/RdrsClients.Tests`.
The main ones live in `Data/Entities.cs` (calculated amounts) and `Services/CreditInfoService.cs`:

- VAT: accommodation and venue 15%, food 5% (rates copied onto each bill from `VATInfo` A and B).
  Grand total = total + VAT.
- Bill Summary Number = `RDRS/GH/` + record ID, issued on first save.
- Paid amount = grand total − deducted VAT − deducted TAX − other deduction. Deducted VAT is 15% of
  accommodation + venue and 5% of food, unless staff mark the base as different.
- VAT Live = settled with VAT deducted and no VAT challan yet; VAT Settle = a VAT challan received. TAX the same.
- Reminder emails: Outstanding balance (unpaid list), VAT documents (VAT Live), TAX documents (TAX Live),
  Payment confirmation (after settling). Every send is logged in `EmailNotification`.

## Run locally

```
# SQL Server in Docker with the restored backup, then:
cd src/RdrsClients.Web
# appsettings.Development.json holds the local connection string
dotnet run
dotnet run -- --set-password Admin "TestPass123"   # set a password for local testing
```

## Deployment

Automatic on every push to `main`. See [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).
