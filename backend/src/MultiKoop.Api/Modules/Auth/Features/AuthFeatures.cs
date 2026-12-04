using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;
using MultiKoop.Api.Modules.Auth.Services;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Features;

/// <summary>Kilit/kota yanıtı: kayıtlı ve kayıtsız TC için AYNI (429). Audit'e yazılmaz (tekrarlayan ret audit'i şişirmesin).</summary>
public sealed class AuthLockedException()
    : ApiException(ApiErrorCodes.TooManyAttempts, "Çok fazla hatalı deneme yapıldı. Lütfen daha sonra tekrar deneyin ya da “PIN'imi unuttum” ile yeni PIN belirleyin.",
        StatusCodes.Status429TooManyRequests), ISuppressFailureAudit;

internal static class AuthErrors
{
    /// <summary>Tüm giriş hatalarında (kayıtlı/kayıtsız TC, yanlış PIN, aktive edilmemiş/pasif/PIN'i geçersiz hesap) AYNI mesaj ve durum.</summary>
    public static ApiException InvalidCredentials() => new(ApiErrorCodes.Unauthorized,
        "TC kimlik numarası veya PIN hatalı. İlk kez giriyorsanız ya da PIN'inizi unuttuysanız “PIN'imi unuttum / ilk giriş” ile devam edin.",
        StatusCodes.Status401Unauthorized);

    public static ApiException InvalidOtp() => new(ApiErrorCodes.InvalidOtp,
        "Doğrulama kodu hatalı ya da süresi dolmuş. Yeni kod isteyebilirsiniz.", StatusCodes.Status400BadRequest);

    public static ApiException InvalidSession() => new(ApiErrorCodes.Unauthorized,
        "Oturum geçersiz ya da süresi dolmuş; yeniden giriş yapın.", StatusCodes.Status401Unauthorized);

    public static RequestValidationException Field(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}

internal static class AuthValidation
{
    public static IRuleBuilderOptions<T, string?> TcFormat<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().WithMessage("TC kimlik numarası zorunludur.")
            .Must(NationalId.HasValidFormat).WithMessage("TC kimlik numarası 11 haneli olmalıdır.");

    public static IRuleBuilderOptions<T, string?> PinFormat<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().WithMessage("PIN zorunludur.")
            .Must(p => p is { Length: PinPolicy.Length } && p.All(char.IsAsciiDigit)).WithMessage(PinPolicy.Message(PinViolation.Format));
}

// ---- 1. İlk giriş / PIN'imi unuttum: OTP isteği ----
public sealed record OtpRequestAcceptedDto(string Message, int ValidMinutes);

/// <summary>
/// TC + telefon ile OTP ister. Yanıt HER durumda aynıdır (içerik, durum kodu ve süre): istek yolunda yalnızca tek bir kuyruk satırı
/// eklenir; eşleştirme, kota ve SMS gönderimi arka plan çalışanındadır (<see cref="OtpJobProcessor"/>).
/// </summary>
[AnonymousAccess]
public sealed record RequestOtpCommand(string NationalId, string Phone) : ICommand<OtpRequestAcceptedDto>;

public sealed class RequestOtpValidator : AbstractValidator<RequestOtpCommand>
{
    public RequestOtpValidator()
    {
        RuleFor(x => x.NationalId).TcFormat();
        RuleFor(x => x.Phone).ValidPhone();
    }
}

internal sealed class RequestOtpHandler(
    AppDbContext db, INationalIdProtector protector, IClientIp ip, IOptions<AuthOptions> options, TimeProvider time)
    : ICommandHandler<RequestOtpCommand, OtpRequestAcceptedDto>
{
    public async Task<OtpRequestAcceptedDto> Handle(RequestOtpCommand c, CancellationToken ct)
    {
        PhoneNumber.TryNormalize(c.Phone, out var phone);
        var now = time.GetUtcNow();
        var o = options.Value.Otp;
        var ipHash = ip.Hash;

        // Kuyruğu şişirme koruması: sınır aşılsa da yanıt ve yapılan iş (sayım + ekleme/atlama) dışarıdan ayırt edilemez.
        var recent = await db.OtpRequestJobs.CountAsync(j => j.IpHash == ipHash && j.CreatedAt > now.AddHours(-1), ct);
        if (recent < o.MaxQueuedPerIpPerHour)
        {
            db.OtpRequestJobs.Add(new OtpRequestJob
            {
                Id = Guid.CreateVersion7(), TcHash = protector.Hash(c.NationalId), PhoneHash = protector.Hash("phone:" + phone), IpHash = ipHash, CreatedAt = now,
            });
            await db.SaveChangesAsync(ct);
        }
        return new OtpRequestAcceptedDto("Bilgiler kayıtlarla eşleşiyorsa telefonunuza doğrulama kodu gönderilecektir.", o.ValidMinutes);
    }
}

// ---- 2. OTP doğrulama -> PIN belirleme ----
[AnonymousAccess]
public sealed record SetPinWithOtpCommand(string NationalId, string Code, string NewPin) : ICommand<AuthTokensDto>;

public sealed class SetPinWithOtpValidator : AbstractValidator<SetPinWithOtpCommand>
{
    public SetPinWithOtpValidator()
    {
        RuleFor(x => x.NationalId).TcFormat();
        RuleFor(x => x.Code).NotEmpty().WithMessage("Doğrulama kodu zorunludur.")
            .Must(OtpPolicy.IsWellFormed).WithMessage("Doğrulama kodu 6 haneli olmalıdır.");
        RuleFor(x => x.NewPin).PinFormat();
    }
}

internal sealed class SetPinWithOtpHandler(
    AppDbContext db, INationalIdProtector protector, IPinHasher pins, SessionService sessions, IOtpAttemptRecorder attempts,
    IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time, IOptions<AuthOptions> options)
    : ICommandHandler<SetPinWithOtpCommand, AuthTokensDto>
{
    public async Task<AuthTokensDto> Handle(SetPinWithOtpCommand c, CancellationToken ct)
    {
        var tcHash = protector.Hash(c.NationalId);
        var now = time.GetUtcNow();
        var user = await db.Users.Include(u => u.Person).FirstOrDefaultAsync(u => u.Person.NationalIdHash == tcHash, ct);
        if (user is not null) audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = "OTP ile PIN belirleme denendi." };

        var otp = user is { Status: not UserStatus.Inactive }
            ? await db.OtpCodes.FirstOrDefaultAsync(x => x.UserId == user.Id && x.ConsumedAt == null && x.InvalidatedAt == null, ct)
            : null;

        // Kod yoksa da aynı HMAC işi yapılır (zamanlama).
        var expected = protector.Hash($"otp:{otp?.Id ?? Guid.Empty}:{c.Code}");
        var matches = otp is not null && AuthCrypto.FixedTimeEquals(expected, otp.CodeHash);
        var outcome = otp is null
            ? OtpOutcome.Unusable
            : OtpPolicy.Evaluate(now, otp.ExpiresAt, otp.FailedAttempts, options.Value.Otp.MaxWrongAttempts, false, matches);
        if (outcome != OtpOutcome.Ok)
        {
            if (outcome == OtpOutcome.Wrong) await attempts.RecordWrong(tcHash, otp!.Id, ct);
            throw AuthErrors.InvalidOtp();
        }

        // Kod doğru: PIN kuralları (yalnızca kod sahibi görür; kod tüketilmez, tekrar denenebilir).
        var person = user!.Person;
        var violation = PinPolicy.Check(c.NewPin, protector.Decrypt(person.NationalIdEncrypted), person.Phone);
        if (violation != PinViolation.None) throw AuthErrors.Field("newPin", PinPolicy.Message(violation));

        // Çift tüketimi önle: aynı koda eşzamanlı iki doğru istek.
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);
        await db.Entry(otp!).ReloadAsync(ct);
        if (otp!.ConsumedAt is not null || otp.InvalidatedAt is not null) throw AuthErrors.InvalidOtp();

        otp.ConsumedAt = now;
        // Eski oturumlar/cihazlar iptal (PIN unutuldu: ele geçirilmiş olabilir); yenisi aşağıda açılır.
        await sessions.RevokeAll(user, clearPin: false, "pin_reset", ct);
        user.PinHash = pins.Hash(user.Id, c.NewPin);
        user.PinSetAt = now;
        user.LastLoginAt = now;
        if (user.Status == UserStatus.NotActivated) user.Status = UserStatus.Active;

        var tokens = sessions.StartSession(user, null); // eski cihazlar iptal edildi: her zaman yeni cihaz
        audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = "PIN OTP ile belirlendi; hesap aktif; eski oturumlar kapatıldı." };
        await db.SaveChangesAsync(ct);

        var id = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return tokens;
    }
}

// ---- 3. Giriş ----
[AnonymousAccess]
public sealed record LoginCommand(string NationalId, string Pin, string? DeviceToken) : ICommand<AuthTokensDto>;

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.NationalId).TcFormat();
        RuleFor(x => x.Pin).PinFormat();
    }
}

internal sealed class LoginHandler(
    AppDbContext db, INationalIdProtector protector, IPinHasher pins, SessionService sessions, ILoginGuard guard,
    IClientIp ip, IAuditContext audit, TimeProvider time)
    : ICommandHandler<LoginCommand, AuthTokensDto>
{
    public async Task<AuthTokensDto> Handle(LoginCommand c, CancellationToken ct)
    {
        var tcHash = protector.Hash(c.NationalId);
        var ipHash = ip.Hash;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Person.NationalIdHash == tcHash, ct);
        if (user is not null) audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = "Giriş denendi." };

        // Tanınan cihaz kilitlenmez; kilit kuralları yalnızca tanınmayan cihaza uygulanır.
        var device = await sessions.FindRecognizedDevice(c.DeviceToken, user?.Id, ct);
        var recognized = device is not null;
        if (LockPolicy.LocksApplyTo(recognized) && await guard.ActiveLockUntil(tcHash, ipHash, ct) is not null)
            throw new AuthLockedException();

        // Kullanıcı yok / aktif değil / PIN yok: aynı maliyette sahte doğrulama (süre ayırt edilemesin).
        var hash = user is { Status: UserStatus.Active } ? user.PinHash : null;
        if (!pins.Verify(user?.Id ?? Guid.Empty, hash, c.Pin))
        {
            if (recognized) await guard.RecordRecognizedDeviceFailure(tcHash, device!.Id, ct);
            else if ((await guard.RecordUnrecognizedFailure(tcHash, ipHash, user?.Id, ct)).AlreadyLocked) throw new AuthLockedException();
            throw AuthErrors.InvalidCredentials();
        }

        user!.LastLoginAt = time.GetUtcNow();
        var tokens = sessions.StartSession(user, device);
        audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = recognized ? "Giriş yapıldı (tanınan cihaz)." : "Giriş yapıldı (yeni/tanınmayan cihaz)." };
        await db.SaveChangesAsync(ct);
        return tokens;
    }
}

// ---- 4. Refresh ----
[AnonymousAccess]
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthTokensDto>;

public sealed class RefreshTokenValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenValidator() => RuleFor(x => x.RefreshToken).NotEmpty().WithMessage("Yenileme belirteci zorunludur.").MaximumLength(100).WithMessage("Yenileme belirteci geçersiz.");
}

internal sealed class RefreshTokenHandler(
    AppDbContext db, SessionService sessions, ISessionTheftHandler theft, IAuditContext audit, TimeProvider time)
    : ICommandHandler<RefreshTokenCommand, AuthTokensDto>
{
    public async Task<AuthTokensDto> Handle(RefreshTokenCommand c, CancellationToken ct)
    {
        var hash = AuthCrypto.Sha256(c.RefreshToken);
        var found = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct) ?? throw AuthErrors.InvalidSession();

        // Aynı zincirde eşzamanlı yenilemeler serileşir; durum kilit altında yeniden okunur.
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(found.FamilyId), ct);
        await db.Entry(found).ReloadAsync(ct);
        audit.Details = new AuditDetails { TargetUserId = found.UserId, Summary = "Oturum yenilendi." };
        var now = time.GetUtcNow();

        if (found.UsedAt is not null)
        {
            // Rotasyonla zaten kullanılmış token yeniden geldi: çalınma şüphesi -> zincirin tamamı iptal (ayrı kapsamda kalıcı).
            audit.Details = new AuditDetails { TargetUserId = found.UserId, Summary = "Kullanılmış yenileme belirteci tekrar kullanıldı; zincir iptal edildi." };
            await theft.RevokeFamilyAsTheft(found.FamilyId, found.UserId, ct);
            throw AuthErrors.InvalidSession();
        }
        if (found.RevokedAt is not null || now >= found.ExpiresAt || now >= found.FamilyExpiresAt) throw AuthErrors.InvalidSession();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == found.UserId, ct);
        var device = await db.TrustedDevices.FirstOrDefaultAsync(d => d.Id == found.DeviceId, ct);
        if (user is not { Status: UserStatus.Active } || device is null || device.RevokedAt is not null) throw AuthErrors.InvalidSession();

        var tokens = sessions.Rotate(user, found, device);
        await db.SaveChangesAsync(ct);
        return tokens;
    }
}

// ---- 5. Çıkış ----
public sealed record LogoutResult(bool Done);

/// <summary>Refresh belirtecinin zincirini ve cihaz tanımasını iptal eder. Belirteç bilinmiyorsa da aynı yanıt (idempotent).</summary>
[AnonymousAccess]
public sealed record LogoutCommand(string? RefreshToken) : ICommand<LogoutResult>;

internal sealed class LogoutHandler(AppDbContext db, IAuditContext audit, TimeProvider time) : ICommandHandler<LogoutCommand, LogoutResult>
{
    public async Task<LogoutResult> Handle(LogoutCommand c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.RefreshToken) || c.RefreshToken.Length > 100) return new LogoutResult(true);
        var hash = AuthCrypto.Sha256(c.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null) return new LogoutResult(true);

        var now = time.GetUtcNow();
        audit.Details = new AuditDetails { TargetUserId = token.UserId, Summary = "Çıkış: oturum zinciri ve cihaz tanıması iptal edildi." };
        foreach (var t in await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct))
        { t.RevokedAt = now; t.RevokeReason = "logout"; }
        var device = await db.TrustedDevices.FirstOrDefaultAsync(d => d.Id == token.DeviceId && d.RevokedAt == null, ct);
        if (device is not null) { device.RevokedAt = now; device.RevokeReason = "logout"; }
        await db.SaveChangesAsync(ct);
        return new LogoutResult(true);
    }
}

// ---- 6. PIN değiştirme ----
/// <summary>Giriş yapmış kullanıcı: eski PIN + yeni PIN. Diğer tüm oturumlar/cihazlar kapanır; çağıran yeni oturum belirteçlerini alır.</summary>
[AuthenticatedOnly]
public sealed record ChangePinCommand(string CurrentPin, string NewPin, string? DeviceToken) : ICommand<AuthTokensDto>;

public sealed class ChangePinValidator : AbstractValidator<ChangePinCommand>
{
    public ChangePinValidator()
    {
        RuleFor(x => x.CurrentPin).PinFormat();
        RuleFor(x => x.NewPin).PinFormat();
        RuleFor(x => x.NewPin).NotEqual(x => x.CurrentPin).WithMessage("Yeni PIN eskisinden farklı olmalıdır.");
    }
}

internal sealed class ChangePinHandler(
    AppDbContext db, ICurrentUser me, INationalIdProtector protector, IPinHasher pins, SessionService sessions, ILoginGuard guard,
    IClientIp ip, IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time)
    : ICommandHandler<ChangePinCommand, AuthTokensDto>
{
    public async Task<AuthTokensDto> Handle(ChangePinCommand c, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.Person).FirstAsync(u => u.Id == me.UserId!.Value, ct);
        var tcHash = user.Person.NationalIdHash;
        audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = "PIN değiştirme denendi." };

        // Çalınmış erişim belirteciyle eski PIN tahmini yapılamasın: giriş ile aynı kilit/cihaz kuralları.
        var device = await sessions.FindRecognizedDevice(c.DeviceToken, user.Id, ct);
        var recognized = device is not null;
        if (LockPolicy.LocksApplyTo(recognized) && await guard.ActiveLockUntil(tcHash, ip.Hash, ct) is not null)
            throw new AuthLockedException();

        if (!pins.Verify(user.Id, user.PinHash, c.CurrentPin))
        {
            if (recognized) await guard.RecordRecognizedDeviceFailure(tcHash, device!.Id, ct);
            else if ((await guard.RecordUnrecognizedFailure(tcHash, ip.Hash, user.Id, ct)).AlreadyLocked) throw new AuthLockedException();
            throw AuthErrors.Field("currentPin", "Mevcut PIN hatalı.");
        }

        var violation = PinPolicy.Check(c.NewPin, protector.Decrypt(user.Person.NationalIdEncrypted), user.Person.Phone);
        if (violation != PinViolation.None) throw AuthErrors.Field("newPin", PinPolicy.Message(violation));

        var now = time.GetUtcNow();
        await sessions.RevokeAll(user, clearPin: false, "pin_changed", ct);
        user.PinHash = pins.Hash(user.Id, c.NewPin);
        user.PinSetAt = now;
        user.LastLoginAt = now;
        var tokens = sessions.StartSession(user, null);
        audit.Details = new AuditDetails { TargetUserId = user.Id, Summary = "PIN değiştirildi; diğer oturumlar kapatıldı." };
        await db.SaveChangesAsync(ct);

        var id = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return tokens;
    }
}
