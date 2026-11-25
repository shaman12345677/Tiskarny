using Microsoft.EntityFrameworkCore;
using Tiskarny.Models;

namespace Tiskarny.Data;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<Supply> Supplies => Set<Supply>();
    public DbSet<PrinterAlert> Alerts => Set<PrinterAlert>();
    public DbSet<Setting> Settings => Set<Setting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Printer>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.Name).HasMaxLength(200);
            entity.Property(p => p.Host).HasMaxLength(255);
            entity.Property(p => p.Location).HasMaxLength(200);
            entity.Property(p => p.Community).HasMaxLength(64);
            entity.Property(p => p.Status).HasMaxLength(32);
            entity.Property(p => p.Message).HasMaxLength(1000);
            entity.Property(p => p.Model).HasMaxLength(300);
            entity.Property(p => p.Serial).HasMaxLength(120);
            entity.Property(p => p.Display).HasMaxLength(500);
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
            entity.HasIndex(a => a.CreatedUtc);
            entity.HasIndex(a => a.IsRead);
            entity.HasOne(a => a.Printer)
                .WithMany(p => p.Alerts)
                .HasForeignKey(a => a.PrinterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Setting>(entity =>
        {
            entity.HasKey(s => s.Key);
            entity.Property(s => s.Key).HasMaxLength(80);
            entity.Property(s => s.Value).HasMaxLength(4000);
        });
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
        db.SaveChanges();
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
}
