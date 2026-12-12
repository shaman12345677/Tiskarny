using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Api;
using Tiskarny.Data;
using Tiskarny.Logging;
using Tiskarny.Models;
using Tiskarny.Services;
using Tiskarny.Snmp;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Host.UseWindowsService(options => options.ServiceName = "Tiskarny");
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MinRequestBodyDataRate = null;
    options.Limits.MinResponseDataRate = null;
});

var paths = DataPaths.Resolve(builder.Configuration["DataDir"]);
try
{
    foreach (var file in Directory.EnumerateFiles(paths.LogDirectory, "tiskarny-*.log"))
    {
        if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-14))
            File.Delete(file);
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
}

builder.Logging.AddProvider(new DailyFileLoggerProvider(paths.LogDirectory));
builder.Services.AddSingleton(paths);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(paths.DataDirectory, "keys")))
    .SetApplicationName("Tiskarny");
builder.Services.AddDbContext<AppDb>(options =>
    options.UseSqlite($"Data Source={paths.DatabasePath};Cache=Shared;Default Timeout=10"));
builder.Services.AddScoped<SettingsStore>();
builder.Services.AddScoped<ApiTokenService>();
builder.Services.AddSingleton<SetupState>();
builder.Services.AddSingleton<LoginRateLimiter>();
builder.Services.AddSingleton<SnmpProbe>();
builder.Services.AddSingleton<NetworkScanner>();
builder.Services.AddSingleton<MonitoringService>();
builder.Services.AddScoped<Mailer>();
builder.Services.AddSingleton<ApnsPusher>();
builder.Services.AddHostedService<PrinterPoller>();
builder.Services.AddSingleton<UpdateChecker>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<UpdateChecker>());
builder.Services.AddMemoryCache();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/prihlaseni";
        options.AccessDeniedPath = "/prihlaseni";
        options.Cookie.Name = "tiskarny";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }

            ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
    })
    .AddScheme<AuthenticationSchemeOptions, BearerAuthHandler>(BearerAuth.Scheme, _ => { });
builder.Services.AddAuthorization(options =>
{
    // Jen cookie — Bearer v fallbacku posílá WWW-Authenticate a Safari na iPhonu
    // místo přihlášení stáhne prázdný document.txt.
    options.FallbackPolicy = new AuthorizationPolicyBuilder(CookieAuthenticationDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .Build();
    options.AddPolicy(BearerAuth.Policy, policy =>
        policy.AddAuthenticationSchemes(BearerAuth.Scheme)
            .RequireAuthenticatedUser());
});
builder.Services.AddRazorPages();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Database.EnsureCreated();
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    AppDb.UpgradeSchema(db);
    DbSeeder.Seed(db);
    EncryptLegacySecrets(db);
}

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/chyba");

app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        if (ctx.Response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true)
            ctx.Response.Headers.CacheControl = "no-store";
        // Základní bezpečnostní hlavičky (CSP mírná — Razor + inline styly v e-mailech nejdou sem).
        ctx.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
        ctx.Response.Headers.TryAdd("Referrer-Policy", "no-referrer");
        ctx.Response.Headers.TryAdd("X-Frame-Options", "DENY");
        ctx.Response.Headers.TryAdd(
            "Content-Security-Policy",
            "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'");
        return Task.CompletedTask;
    });
    await next();
});
app.UseStaticFiles();
app.UseAuthentication();
app.Use(async (ctx, next) =>
{
    if (IsOpen(ctx.Request.Path))
    {
        await next();
        return;
    }

    var setup = ctx.RequestServices.GetRequiredService<SetupState>();
    var db = ctx.RequestServices.GetRequiredService<AppDb>();
    if (!await setup.IsConfiguredAsync(db, ctx.RequestAborted))
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new { error = "Aplikace ještě není nastavená." });
            return;
        }

        ctx.Response.Redirect("/prvni-spusteni");
        return;
    }

    await next();
});
app.UseAuthorization();
app.UseAntiforgery();
ApiEndpoints.Map(app);
app.MapRazorPages();
app.Run();

static bool IsOpen(PathString path) =>
    path.StartsWithSegments("/prvni-spusteni")
    || path.StartsWithSegments("/api/login")
    || path.StartsWithSegments("/css")
    || path.StartsWithSegments("/favicon.svg")
    || path.StartsWithSegments("/chyba");

static void EncryptLegacySecrets(AppDb db)
{
    string[] keys =
    [
        SettingKeys.SmtpPassword,
        SettingKeys.ApnsKeyP8,
        SettingKeys.UpdateToken
    ];
    var changed = false;
    foreach (var key in keys)
    {
        var row = db.Settings.Find(key);
        if (row is null || string.IsNullOrEmpty(row.Value))
            continue;
        if (Tiskarny.Security.SecretBox.IsLegacySealed(row.Value))
        {
            row.Value = Tiskarny.Security.SecretBox.MigrateToCurrent(row.Value);
            changed = true;
            continue;
        }

        if (Tiskarny.Security.SecretBox.IsSealed(row.Value))
            continue;
        row.Value = Tiskarny.Security.SecretBox.Seal(row.Value);
        changed = true;
    }

    foreach (var printer in db.Printers)
    {
        if (string.IsNullOrEmpty(printer.Community))
            continue;
        if (Tiskarny.Security.SecretBox.IsLegacySealed(printer.Community))
        {
            printer.Community = Tiskarny.Security.SecretBox.MigrateToCurrent(printer.Community);
            changed = true;
            continue;
        }

        if (Tiskarny.Security.SecretBox.IsSealed(printer.Community))
            continue;
        printer.Community = SettingsStore.ProtectCommunity(printer.Community);
        changed = true;
    }

    if (changed)
        db.SaveChanges();
}
