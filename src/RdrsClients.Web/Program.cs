using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using RdrsClients.Web.Components;
using RdrsClients.Web.Data;
using RdrsClients.Web.Services;

QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
ReportService.RegisterFonts(AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices(o =>
{
    o.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomRight;
    o.SnackbarConfiguration.VisibleStateDuration = 3000;
});

builder.Services.AddDbContextFactory<RdrsDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Rdrs")
                   ?? throw new InvalidOperationException("Connection string 'Rdrs' is missing.")));

builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddScoped<CreditInfoService>();
builder.Services.AddScoped<ContactService>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<UserService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/account/login";
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.Cookie.Name = "rdrs.auth";
        o.AccessDeniedPath = "/";
        o.Events.OnValidatePrincipal = SessionGuard.ValidateCookieAsync;
    });
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, RevalidatingAuthStateProvider>();
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHealthChecks();

var app = builder.Build();

// Command-line admin tasks, e.g. on the server:
//   dotnet RdrsClients.Web.dll --set-password Admin "NewPassword"
//   dotnet RdrsClients.Web.dll --create-user Reception2 "Password" Operator
//   dotnet RdrsClients.Web.dll --create-admin Tuhin "Password"
if (args.Length > 0 && args[0].StartsWith("--"))
{
    using var scope = app.Services.CreateScope();
    var users = scope.ServiceProvider.GetRequiredService<UserService>();
    switch (args[0])
    {
        case "--set-password" when args.Length >= 3:
            await users.SetPasswordAsync(args[1], args[2]);
            Console.WriteLine($"Password set for {args[1]}.");
            return;
        case "--create-admin" when args.Length >= 3:
            await users.CreateAsync(args[1], args[2], UserService.UserRoleNames(true));
            Console.WriteLine($"Administrator {args[1]} created.");
            return;
        case "--create-user" when args.Length >= 3:
            await users.CreateAsync(args[1], args[2], args.Skip(3).DefaultIfEmpty(UserService.OperatorRole));
            Console.WriteLine($"User {args[1]} created.");
            return;
    }
}

// One-off data fix from the plan (rule 4): the old app left new bills without a Bill Summary Number
// until their second save. The number is always RDRS/GH/ + ID, so fill in any that are missing.
using (var scope = app.Services.CreateScope())
{
    var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<RdrsDbContext>>().CreateDbContextAsync();
    var filled = await db.Database.ExecuteSqlRawAsync(
        "UPDATE CreditInfo SET BillSummaryNumber = 'RDRS/GH/' + CAST(OID AS nvarchar(20)) WHERE BillSummaryNumber IS NULL OR BillSummaryNumber = ''");
    if (filled > 0) app.Logger.LogInformation("Filled {Count} missing Bill Summary Numbers", filled);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapHealthChecks("/health").AllowAnonymous();

// ---- Login / logout ----
app.MapPost("/account/login", async (HttpContext http, UserService users, [FromForm] string userName, [FromForm] string password, [FromForm] string? returnUrl) =>
{
    var (user, error) = await users.CheckPasswordAsync(userName.Trim(), password);
    var safeReturn = !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") ? returnUrl : "/";
    if (user is null)
        return Results.Redirect($"/account/login?error={Uri.EscapeDataString(error!)}&returnUrl={Uri.EscapeDataString(safeReturn)}");
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, UserService.Principal(user));
    return Results.LocalRedirect(safeReturn);
}).AllowAnonymous();

app.MapPost("/account/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/account/login");
});

// ---- File downloads (reports and list exports) ----
var files = app.MapGroup("/files").RequireAuthorization();

files.MapGet("/report/{kind}.{format}", async (ReportKind kind, string format, string month, ReportService reports) =>
{
    var doc = await reports.BuildAsync(kind, month);
    var name = $"{ReportService.Title(kind)} {month}";
    return format == "xlsx"
        ? Results.File(ReportService.ToExcel(doc), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx")
        : Results.File(ReportService.ToPdf(doc), "application/pdf", enableRangeProcessing: false);
});

files.MapGet("/list/{list}.{format}", async (CreditList list, string format, CreditInfoService credits) =>
{
    var doc = ReportService.CreditListDocument(list, await credits.ListAsync(list));
    var name = $"{CreditInfoService.Title(list)} {DateTime.Today:yyyy-MM-dd}";
    return format == "xlsx"
        ? Results.File(ReportService.ToExcel(doc), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx")
        : Results.File(ReportService.ToPdf(doc), "application/pdf");
});

files.MapGet("/contact/{id:int}/letter.pdf", async (int id, ContactService contacts) =>
{
    var c = await contacts.GetAsync(id);
    return c is null ? Results.NotFound() : Results.File(ReportService.ToPdf(ReportService.ContactLetter(c)), "application/pdf");
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
