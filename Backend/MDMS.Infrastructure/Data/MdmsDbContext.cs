using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data;

public sealed class MdmsDbContext(DbContextOptions<MdmsDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<MeterReading> MeterReadings => Set<MeterReading>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<MeterAlert> Alerts => Set<MeterAlert>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ZoneSettings> ZoneSettings => Set<ZoneSettings>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).HasMaxLength(320).IsRequired();
            entity.Property(user => user.FullName).HasMaxLength(160).IsRequired();
            entity.Property(user => user.PasswordHash).IsRequired();
            entity.Property(user => user.Role).HasConversion<string>().HasMaxLength(32);
            entity.HasOne(user => user.Zone)
                .WithMany(zone => zone.Users)
                .HasForeignKey(user => user.ZoneId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Zone>(entity =>
        {
            entity.HasIndex(zone => zone.Code).IsUnique();
            entity.Property(zone => zone.Code).HasMaxLength(32).IsRequired();
            entity.Property(zone => zone.Name).HasMaxLength(160).IsRequired();
            entity.Property(zone => zone.City).HasMaxLength(120).IsRequired();
            entity.Property(zone => zone.State).HasMaxLength(120).IsRequired();
        });

        modelBuilder.Entity<Meter>(entity =>
        {
            entity.HasIndex(meter => meter.SerialNumber).IsUnique();
            entity.Property(meter => meter.SerialNumber).HasMaxLength(64).IsRequired();
            entity.Property(meter => meter.Address).HasMaxLength(320).IsRequired();
            entity.Property(meter => meter.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(meter => meter.Owner)
                .WithMany(user => user.Meters)
                .HasForeignKey(meter => meter.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(meter => meter.Zone)
                .WithMany(zone => zone.Meters)
                .HasForeignKey(meter => meter.ZoneId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MeterReading>(entity =>
        {
            entity.HasIndex(reading => new { reading.MeterId, reading.ReadAtUtc }).IsUnique();
            entity.Property(reading => reading.ConsumptionKwh).HasPrecision(12, 3);
            entity.HasOne(reading => reading.Meter)
                .WithMany(meter => meter.Readings)
                .HasForeignKey(reading => reading.MeterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Bill>(entity =>
        {
            entity.HasIndex(bill => new { bill.MeterId, bill.PeriodStart, bill.PeriodEnd }).IsUnique();
            entity.Property(bill => bill.AmountInr).HasPrecision(12, 2);
            entity.Property(bill => bill.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(bill => bill.Meter)
                .WithMany(meter => meter.Bills)
                .HasForeignKey(bill => bill.MeterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeterAlert>(entity =>
        {
            entity.Property(alert => alert.Title).HasMaxLength(240).IsRequired();
            entity.Property(alert => alert.Severity).HasMaxLength(32).IsRequired();
            entity.Property(alert => alert.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(alert => alert.Meter)
                .WithMany()
                .HasForeignKey(alert => alert.MeterId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ZoneSettings>(entity =>
        {
            entity.HasKey(settings => settings.ZoneId);
            entity.HasOne(settings => settings.Zone)
                .WithOne()
                .HasForeignKey<ZoneSettings>(settings => settings.ZoneId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.HasIndex(token => token.UserId);
            entity.Property(token => token.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(token => token.UsedAtUtc).IsConcurrencyToken();
            entity.HasOne(token => token.User)
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.Property(log => log.Action).HasMaxLength(120).IsRequired();
            entity.Property(log => log.EntityType).HasMaxLength(120).IsRequired();
            entity.Property(log => log.EntityId).HasMaxLength(120).IsRequired();
            entity.HasOne(log => log.User)
                .WithMany()
                .HasForeignKey(log => log.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
