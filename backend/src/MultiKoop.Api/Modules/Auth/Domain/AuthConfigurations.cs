using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Domain;

internal sealed class OtpCodeConfiguration : IEntityTypeConfiguration<OtpCode>
{
    public void Configure(EntityTypeBuilder<OtpCode> b)
    {
        b.ToTable("otp_codes");
        b.HasKey(x => x.Id);
        b.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        // Kullanıcı başına en fazla bir etkin kod (yeni kod eskisini iptal eder).
        b.HasIndex(x => x.UserId).IsUnique().HasFilter("consumed_at IS NULL AND invalidated_at IS NULL").HasDatabaseName("ux_otp_codes_active_user");
    }
}

internal sealed class TrustedDeviceConfiguration : IEntityTypeConfiguration<TrustedDevice>
{
    public void Configure(EntityTypeBuilder<TrustedDevice> b)
    {
        b.ToTable("trusted_devices");
        b.HasKey(x => x.Id);
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.RevokeReason).HasMaxLength(50);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("refresh_tokens");
        b.HasKey(x => x.Id);
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.RevokeReason).HasMaxLength(50);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<TrustedDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.FamilyId);
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.PreviousTokenId);
    }
}

internal sealed class LoginFailureConfiguration : IEntityTypeConfiguration<LoginFailure>
{
    public void Configure(EntityTypeBuilder<LoginFailure> b)
    {
        b.ToTable("login_failures");
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10).IsRequired().HasDefaultValue(AttemptKind.Login);
        b.Property(x => x.IsPending).HasDefaultValue(false);
        b.Property(x => x.TcHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.IpHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => new { x.TcHash, x.OccurredAt });
        b.HasIndex(x => new { x.TcHash, x.IpHash, x.OccurredAt });
        b.HasIndex(x => x.OccurredAt);
    }
}

internal sealed class LoginLockConfiguration : IEntityTypeConfiguration<LoginLock>
{
    public void Configure(EntityTypeBuilder<LoginLock> b)
    {
        b.ToTable("login_locks");
        b.HasKey(x => x.Id);
        b.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.TcHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.IpHash).HasMaxLength(64);
        b.HasIndex(x => new { x.TcHash, x.LockedUntil });
    }
}

internal sealed class OtpRequestJobConfiguration : IEntityTypeConfiguration<OtpRequestJob>
{
    public void Configure(EntityTypeBuilder<OtpRequestJob> b)
    {
        b.ToTable("otp_request_jobs");
        b.HasKey(x => x.Id);
        b.Property(x => x.TcHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.PhoneHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.IpHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.ProcessedAt);
        b.HasIndex(x => new { x.IpHash, x.CreatedAt });
        b.HasIndex(x => new { x.TcHash, x.PhoneHash, x.CreatedAt });
    }
}

internal sealed class SmsOutboxConfiguration : IEntityTypeConfiguration<SmsOutboxItem>
{
    public void Configure(EntityTypeBuilder<SmsOutboxItem> b)
    {
        b.ToTable("sms_outbox");
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasMaxLength(50).IsRequired();
        b.Property(x => x.Text).HasMaxLength(300).IsRequired();
        b.Property(x => x.FallbackTitle).HasMaxLength(100);
        b.Property(x => x.FallbackBody).HasMaxLength(500);
        b.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.ProcessedAt);
    }
}

internal sealed class OtpQuotaResetConfiguration : IEntityTypeConfiguration<OtpQuotaReset>
{
    public void Configure(EntityTypeBuilder<OtpQuotaReset> b)
    {
        b.ToTable("otp_quota_resets");
        b.HasKey(x => x.Id);
        b.Property(x => x.PhoneHash).HasMaxLength(64).IsRequired();
        b.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.PersonId, x.ResetAt });
        b.HasIndex(x => new { x.PhoneHash, x.ResetAt });
    }
}

internal sealed class SmsLogConfiguration : IEntityTypeConfiguration<SmsLogEntry>
{
    public void Configure(EntityTypeBuilder<SmsLogEntry> b)
    {
        b.ToTable("sms_log");
        b.HasKey(x => x.Id);
        b.Property(x => x.PhoneHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.PersonId, x.Kind, x.SentAt });
        b.HasIndex(x => new { x.PhoneHash, x.Kind, x.SentAt });
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasMaxLength(50).IsRequired();
        b.Property(x => x.Title).HasMaxLength(150).IsRequired();
        b.Property(x => x.Body).HasMaxLength(500).IsRequired();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasIndex(x => new { x.UserId, x.Type, x.CreatedAt });
    }
}
