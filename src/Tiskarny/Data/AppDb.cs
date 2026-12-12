using Microsoft.EntityFrameworkCore;
using Tiskarny.Models;

namespace Tiskarny.Data;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<Supply> Supplies => Set<Supply>();
    public DbSet<PrinterAlert> Alerts => Set<PrinterAlert>();
    public DbSet<PageMonth> PageMonths => Set<PageMonth>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Printer>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.Name).HasMaxLength(200);
            entity.Property(p => p.Host).HasMaxLength(255);
            entity.Property(p => p.Location).HasMaxLength(200);
            entity.Property(p => p.Community).HasMaxLength(2048);
            entity.Property(p => p.Status).HasMaxLength(32);
            entity.Property(p => p.Message).HasMaxLength(1000);
            entity.Property(p => p.Model).HasMaxLength(300);
            entity.Property(p => p.Serial).HasMaxLength(120);
            entity.Property(p => p.Display).HasMaxLength(500);
            entity.Property(p => p.NotifiedState).HasMaxLength(4000);
            entity.HasIndex(p => p.Host);
        });

        modelBuilder.Entity<Supply>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.Name).HasMaxLength(200);
            entity.Property(s => s.Kind).HasMaxLength(32);
            entity.Property(s => s.Color).HasMaxLength(32);
            entity.HasOne(s => s.Printer)
                .WithMany(p => p.Supplies)
                .HasForeignKey(s => s.PrinterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PrinterAlert>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).ValueGeneratedNever();
            entity.Property(a => a.Severity).HasMaxLength(16);
            entity.Property(a => a.Message).HasMaxLength(500);
            entity.Property(a => a.Fingerprint).HasMaxLength(200);
            entity.HasIndex(a => a.CreatedUtc);
            entity.HasIndex(a => a.IsRead);
            entity.HasIndex(a => a.Fingerprint);
            entity.HasOne(a => a.Printer)
                .WithMany(p => p.Alerts)
                .HasForeignKey(a => a.PrinterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PageMonth>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Id).ValueGeneratedNever();
            entity.HasIndex(m => new { m.PrinterId, m.Year, m.Month }).IsUnique();
            entity.HasOne(m => m.Printer)
                .WithMany(p => p.PageMonths)
                .HasForeignKey(m => m.PrinterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Setting>(entity =>
        {
            entity.HasKey(s => s.Key);
            entity.Property(s => s.Key).HasMaxLength(80);
            entity.Property(s => s.Value).HasMaxLength(4000);
        });

        modelBuilder.Entity<ApiToken>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).ValueGeneratedNever();
            entity.Property(t => t.TokenHash).HasMaxLength(128);
            entity.Property(t => t.Label).HasMaxLength(80);
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => t.ExpiresUtc);
        });

        modelBuilder.Entity<PushDevice>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).ValueGeneratedNever();
            entity.Property(d => d.Token).HasMaxLength(200);
            entity.HasIndex(d => d.Token).IsUnique();
        });
    }

    public static void UpgradeSchema(AppDb db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "ApiTokens" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ApiTokens" PRIMARY KEY,
                "TokenHash" TEXT NOT NULL,
                "Label" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL,
                "ExpiresUtc" TEXT NOT NULL,
                "LastUsedUtc" TEXT NULL
            );
            """);
        db.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ApiTokens_TokenHash" ON "ApiTokens" ("TokenHash");
            """);
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "PageMonths" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_PageMonths" PRIMARY KEY,
                "PrinterId" TEXT NOT NULL,
                "Year" INTEGER NOT NULL,
                "Month" INTEGER NOT NULL,
                "StartTotal" INTEGER NULL,
                "StartMono" INTEGER NULL,
                "StartColor" INTEGER NULL,
                "LastTotal" INTEGER NULL,
                "LastMono" INTEGER NULL,
                "LastColor" INTEGER NULL,
                CONSTRAINT "FK_PageMonths_Printers_PrinterId" FOREIGN KEY ("PrinterId") REFERENCES "Printers" ("Id") ON DELETE CASCADE
            );
            """);
        db.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PageMonths_PrinterId_Year_Month"
            ON "PageMonths" ("PrinterId", "Year", "Month");
            """);
        TryAddColumn(db, """ALTER TABLE "Printers" ADD COLUMN "PageCountMono" INTEGER NULL;""");
        TryAddColumn(db, """ALTER TABLE "Printers" ADD COLUMN "PageCountColor" INTEGER NULL;""");
        TryAddColumn(db, """ALTER TABLE "Printers" ADD COLUMN "NotifiedState" TEXT NOT NULL DEFAULT '';""");
        TryAddColumn(db, """ALTER TABLE "Alerts" ADD COLUMN "Fingerprint" TEXT NOT NULL DEFAULT '';""");
        TryAddColumn(db, """ALTER TABLE "Alerts" ADD COLUMN "Notified" INTEGER NOT NULL DEFAULT 0;""");
        // Starší DB mohly mít NULL po dřívější migraci — EF pak padá na GetString.
        db.Database.ExecuteSqlRaw("""UPDATE "Printers" SET "NotifiedState" = '' WHERE "NotifiedState" IS NULL;""");
        db.Database.ExecuteSqlRaw("""UPDATE "Alerts" SET "Fingerprint" = '' WHERE "Fingerprint" IS NULL;""");
        db.Database.ExecuteSqlRaw("""UPDATE "Alerts" SET "Notified" = 0 WHERE "Notified" IS NULL;""");
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "PushDevices" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_PushDevices" PRIMARY KEY,
                "Token" TEXT NOT NULL,
                "CreatedUtc" TEXT NOT NULL,
                "LastSeenUtc" TEXT NOT NULL
            );
            """);
        db.Database.ExecuteSqlRaw(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PushDevices_Token" ON "PushDevices" ("Token");
            """);
        TryAddColumn(db, """ALTER TABLE "PushDevices" ADD COLUMN "Production" INTEGER NULL;""");
    }

    private static void TryAddColumn(AppDb db, string sql)
    {
        try
        {
            db.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex) when (
            ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)
            || (ex.InnerException?.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase) ?? false))
        {
        }
    }
}

public static class DbSeeder
{
    public static void Seed(AppDb db)
    {
        Put(db, SettingKeys.Interval, "60");
        Put(db, SettingKeys.Warning, "15");
        Put(db, SettingKeys.Critical, "5");
        Put(db, SettingKeys.SmtpPort, "587");
        Put(db, SettingKeys.SmtpSecurity, "auto");
        Put(db, SettingKeys.PublicUrl, "http://localhost:5080");
        Put(db, SettingKeys.UpdateEnabled, "1");
        Put(db, SettingKeys.UpdateRepo, "shaman12345677/Tiskarny");
        Put(db, SettingKeys.MailOffline, "1");
        Put(db, SettingKeys.MailWarning, "1");
        Put(db, SettingKeys.MailWindowEnabled, "0");
        Put(db, SettingKeys.MailWindowStart, "06:00");
        Put(db, SettingKeys.MailWindowEnd, "22:00");
        // Push defaultně vypnutý, dokud admin nenastaví APNs (vestavěný klíč z gitu byl odstraněn).
        Put(db, SettingKeys.ApnsEnabled, "0");
        Put(db, SettingKeys.ApnsProduction, "1");
        Put(db, SettingKeys.ApnsBundleId, "cz.samek.tiskarny");
        MigrateMailCategories(db);
        db.SaveChanges();
    }

    private static void MigrateMailCategories(AppDb db)
    {
        var legacy = db.Settings.Find(SettingKeys.MailCritical);
        var legacyOn = legacy is null || legacy.Value != "0";
        var value = legacyOn ? "1" : "0";
        Put(db, SettingKeys.MailToner, value);
        Put(db, SettingKeys.MailPaper, value);
        Put(db, SettingKeys.MailJam, value);
        Put(db, SettingKeys.MailService, value);
    }

    private static void Put(AppDb db, string key, string value)
    {
        if (db.Settings.Find(key) is null)
            db.Settings.Add(new Setting { Key = key, Value = value });
    }
}

public static class SettingKeys
{
    public const string Password = "admin.password";
    public const string Interval = "poll.intervalSeconds";
    public const string Warning = "toner.warningPercent";
    public const string Critical = "toner.criticalPercent";
    public const string SmtpHost = "smtp.host";
    public const string SmtpPort = "smtp.port";
    public const string SmtpUser = "smtp.user";
    public const string SmtpPassword = "smtp.password";
    public const string SmtpFrom = "smtp.from";
    public const string SmtpTo = "smtp.to";
    public const string SmtpSecurity = "smtp.security";
    public const string PublicUrl = "app.publicUrl";
    public const string UpdateEnabled = "update.enabled";
    public const string UpdateToken = "update.githubToken";
    public const string UpdateRepo = "update.githubRepo";
    public const string MailOffline = "email.mailOffline";
    public const string MailCritical = "email.mailCritical";
    public const string MailToner = "email.mailToner";
    public const string MailPaper = "email.mailPaper";
    public const string MailJam = "email.mailJam";
    public const string MailService = "email.mailService";
    public const string MailWarning = "email.mailWarning";
    public const string MailWindowEnabled = "email.windowEnabled";
    public const string MailWindowStart = "email.windowStart";
    public const string MailWindowEnd = "email.windowEnd";
    public const string ApnsEnabled = "apns.enabled";
    public const string ApnsKeyId = "apns.keyId";
    public const string ApnsTeamId = "apns.teamId";
    public const string ApnsBundleId = "apns.bundleId";
    public const string ApnsProduction = "apns.production";
    public const string ApnsKeyP8 = "apns.keyP8";
}
