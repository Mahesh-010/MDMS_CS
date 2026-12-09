using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data;

public sealed class MdmsDbContext(DbContextOptions<MdmsDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<MeterReading> MeterReadings => Set<MeterReading>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<BillDay> BillDays => Set<BillDay>();
    public DbSet<MeterAlert> Alerts => Set<MeterAlert>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ZoneSettings> ZoneSettings => Set<ZoneSettings>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<UserNotificationPreferences> UserNotificationPreferences => Set<UserNotificationPreferences>();
    public DbSet<EnterpriseSettings> EnterpriseSettings => Set<EnterpriseSettings>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<MeterCommand> MeterCommands => Set<MeterCommand>();
    public DbSet<BulkCommandRequest> BulkCommandRequests => Set<BulkCommandRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.ToTable("Users");
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).HasMaxLength(320).IsRequired();
            entity.Property(user => user.UserName).HasMaxLength(320);
            entity.Property(user => user.NormalizedEmail).HasMaxLength(320);
            entity.Property(user => user.NormalizedUserName).HasMaxLength(320);
            entity.Property(user => user.PhoneNumber).HasMaxLength(32);
            entity.Property(user => user.FullName).HasMaxLength(160).IsRequired();
            entity.Property(user => user.Phone).HasMaxLength(32);
            entity.Property(user => user.PasswordHash).IsRequired();
            entity.Property(user => user.Role).HasConversion<string>().HasMaxLength(32);
            entity.Property(user => user.VersionStamp).HasColumnName("ConcurrencyStamp").IsConcurrencyToken();
            entity.Property(user => user.ConcurrencyStamp).HasColumnName("IdentityConcurrencyStamp").IsConcurrencyToken();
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
            entity.Property(zone => zone.Pincode).HasMaxLength(16);
            entity.Property(zone => zone.Description).HasMaxLength(500);
            entity.Property(zone => zone.ConcurrencyStamp).IsConcurrencyToken();
        });

        modelBuilder.Entity<Meter>(entity =>
        {
            entity.HasIndex(meter => meter.SerialNumber).IsUnique();
            entity.Property(meter => meter.SerialNumber).HasMaxLength(64).IsRequired();
            entity.Property(meter => meter.Address).HasMaxLength(320).IsRequired();
            entity.Property(meter => meter.Status).HasMaxLength(32).IsRequired();
            entity.Property(meter => meter.TariffCategory).HasMaxLength(64).IsRequired();
            entity.Property(meter => meter.ConcurrencyStamp).IsConcurrencyToken();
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
            entity.Property(reading => reading.ReadingValue).HasPrecision(14, 3);
            entity.Property(reading => reading.ConsumptionKwh).HasPrecision(12, 3);
            entity.Property(reading => reading.Source).HasMaxLength(64).IsRequired();
            entity.Property(reading => reading.Notes).HasMaxLength(320);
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

        modelBuilder.Entity<BillDay>(entity =>
        {
            entity.HasIndex(day => new { day.BillId, day.ReadingDate }).IsUnique();
            entity.Property(day => day.ReadingValue).HasPrecision(14, 3);
            entity.Property(day => day.ConsumptionKwh).HasPrecision(12, 3);
            entity.Property(day => day.CostInr).HasPrecision(12, 2);
            entity.HasOne(day => day.Bill)
                .WithMany(bill => bill.Days)
                .HasForeignKey(day => day.BillId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PaymentTransaction>(entity =>
        {
            entity.HasIndex(payment => payment.ReferenceNumber).IsUnique();
            entity.HasIndex(payment => new { payment.BillId, payment.Status });
            entity.Property(payment => payment.ReferenceNumber).HasMaxLength(64).IsRequired();
            entity.Property(payment => payment.AmountInr).HasPrecision(12, 2);
            entity.Property(payment => payment.Method).HasMaxLength(32).IsRequired();
            entity.Property(payment => payment.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(payment => payment.Bill).WithMany().HasForeignKey(payment => payment.BillId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeterCommand>(entity =>
        {
            entity.HasIndex(command => new { command.MeterId, command.RequestedAtUtc });
            entity.Property(command => command.Command).HasMaxLength(32).IsRequired();
            entity.Property(command => command.Status).HasMaxLength(32).IsRequired();
            entity.Property(command => command.ErrorMessage).HasMaxLength(500);
            entity.HasOne(command => command.Meter).WithMany().HasForeignKey(command => command.MeterId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(command => command.RequestedByUser).WithMany().HasForeignKey(command => command.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(command => command.BulkCommandRequest).WithMany(request => request.Commands).HasForeignKey(command => command.BulkCommandRequestId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BulkCommandRequest>(entity =>
        {
            entity.HasIndex(request => request.RequestedAtUtc);
            entity.Property(request => request.Command).HasMaxLength(64).IsRequired();
            entity.Property(request => request.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(request => request.RequestedByUser).WithMany().HasForeignKey(request => request.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MeterAlert>(entity =>
        {
            entity.Property(alert => alert.Title).HasMaxLength(240).IsRequired();
            entity.Property(alert => alert.Description).HasMaxLength(500);
            entity.Property(alert => alert.Type).HasMaxLength(64).IsRequired();
            entity.Property(alert => alert.Severity).HasMaxLength(32).IsRequired();
            entity.Property(alert => alert.Status).HasMaxLength(32).IsRequired();
            entity.HasOne(alert => alert.Zone)
                .WithMany()
                .HasForeignKey(alert => alert.ZoneId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(alert => alert.Meter)
                .WithMany()
                .HasForeignKey(alert => alert.MeterId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ZoneSettings>(entity =>
        {
            entity.HasKey(settings => settings.ZoneId);
            entity.Property(settings => settings.ConcurrencyStamp).IsConcurrencyToken();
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
            entity.Property(log => log.Outcome).HasMaxLength(32).IsRequired();
            entity.Property(log => log.Details).HasMaxLength(1000);
            entity.HasOne(log => log.User)
                .WithMany()
                .HasForeignKey(log => log.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasIndex(notification => new { notification.UserId, notification.IsRead, notification.CreatedAtUtc });
            entity.Property(notification => notification.Title).HasMaxLength(200).IsRequired();
            entity.Property(notification => notification.Message).HasMaxLength(1000).IsRequired();
            entity.Property(notification => notification.Type).HasMaxLength(64).IsRequired();
            entity.Property(notification => notification.RelatedEntityType).HasMaxLength(64);
            entity.Property(notification => notification.RelatedEntityId).HasMaxLength(120);
            entity.HasOne(notification => notification.User)
                .WithMany(user => user.Notifications)
                .HasForeignKey(notification => notification.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserNotificationPreferences>(entity =>
        {
            entity.HasKey(pref => pref.UserId);
            entity.HasOne(pref => pref.User)
                .WithOne(user => user.NotificationPreferences)
                .HasForeignKey<UserNotificationPreferences>(pref => pref.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EnterpriseSettings>(entity =>
        {
            entity.Property(settings => settings.TimeZone).HasMaxLength(64).IsRequired();
            entity.Property(settings => settings.DefaultLanguage).HasMaxLength(16).IsRequired();
            entity.Property(settings => settings.Currency).HasMaxLength(16).IsRequired();
            entity.Property(settings => settings.ConcurrencyStamp).IsConcurrencyToken();
        });

        modelBuilder.Entity<ImportJob>(entity =>
        {
            entity.Property(job => job.EntityType).HasMaxLength(64).IsRequired();
            entity.Property(job => job.FileName).HasMaxLength(260).IsRequired();
            entity.Property(job => job.Status).HasMaxLength(32).IsRequired();
            entity.Property(job => job.Summary).HasMaxLength(500);
            entity.Property(job => job.RowResultsJson).IsRequired();
            entity.HasOne(job => job.User)
                .WithMany()
                .HasForeignKey(job => job.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(job => job.Zone)
                .WithMany()
                .HasForeignKey(job => job.ZoneId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
