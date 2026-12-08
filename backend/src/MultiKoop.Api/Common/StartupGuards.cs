namespace MultiKoop.Api.Common;

public static class StartupGuards
{
    /// <summary>
    /// appsettings.Development.json'daki bilinen (repoda açık) anahtar değerleri. Production/Staging'de kullanılırsa açılış durur.
    /// Birim test, bu liste ile Development dosyasındaki değerlerin eşitliğini korur (dosyaya yeni anahtar eklenirse buraya da eklenmeli).
    /// </summary>
    public static readonly IReadOnlyList<string> KnownDevelopmentKeys =
    [
        "ZGV2LW9ubHktZW5jcnlwdGlvbi1rZXktZGV2LW9ubHk=", // NationalId:EncryptionKey
        "ZGV2LW9ubHktaG1hYy1oYXNoLWtleS0tZGV2LW9ubHk=", // NationalId:HashKey
        "ZGV2LW9ubHktand0LXNpZ25pbmcta2V5LS0tLWRldi0=", // Jwt:SigningKey
    ];

    /// <summary>Development ve Testing dışında bağlantı metni zorunludur; yoksa açılışta anlaşılır hatayla durur.</summary>
    public static void EnsureConnectionString(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return;
        if (IsDocumentGeneration) return;
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Default")))
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında veritabanı bağlantı metni tanımlı değil. " +
                "'ConnectionStrings__Default' ortam değişkenini (veya ConnectionStrings:Default ayarını) tanımlayın.");
    }

    /// <summary>
    /// SMS: Development/Testing dışında gerçek bir SMS sağlayıcısı olmadan açılış DURUR (sahte gönderici yalnızca geliştirme/test içindir;
    /// aksi hâlde OTP'ler kimseye ulaşmaz ve kullanıcılar giriş yapamaz). Gerçek sağlayıcı Faz 9'da eklenir; o zaman
    /// <c>Sms:Provider</c> o sağlayıcının adına ayarlanır. Şimdilik izin verilen tek değer yoktur.
    /// </summary>
    public static void EnsureSmsConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing") || IsDocumentGeneration) return;
        var provider = configuration["Sms:Provider"];
        if (string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "Console", StringComparison.OrdinalIgnoreCase) || !RealSmsProviders.Contains(provider))
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında gerçek bir SMS sağlayıcısı yapılandırılmamış ('Sms:Provider'); sahte (konsol) SMS gönderici yalnızca Development/Testing içindir. " +
                "Gerçek sağlayıcı (Netgsm/İletiMerkezi) Faz 9'da eklenecek.");
    }

    /// <summary>
    /// Çerez modu (web) için Production'da <c>Auth:AllowedOrigins</c> ZORUNLUDUR (örn. <c>Auth__AllowedOrigins__0=https://alan-adi</c>): reverse proxy arkasında
    /// istek şeması/ana bilgisayarı tarayıcının Origin'iyle eşleşmeyebilir; boşsa tüm çerez modu POST'ları reddedilir. Yoksa açılış durur.
    /// </summary>
    public static void EnsureAuthOrigins(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing") || IsDocumentGeneration) return;
        var origins = configuration.GetSection("Auth:AllowedOrigins").Get<string[]>() ?? [];
        if (!origins.Any(o => Uri.TryCreate(o, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")))
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında 'Auth:AllowedOrigins' tanımlı değil. Web paneli çerez modu için panelin kaynağını verin: " +
                "Auth__AllowedOrigins__0=https://<alan-adı> (Caddy arkasında istek şeması http göründüğü için gereklidir).");
    }

    /// <summary>Kayıtlı gerçek SMS sağlayıcı adları (Faz 9'da doldurulur).</summary>
    public static readonly IReadOnlyList<string> RealSmsProviders = [];

    /// <summary>Build sırasında OpenAPI üretimi uygulamayı (veritabanına bağlanmadan) başlatır; bu durumda koruma/başlatma işleri atlanır.</summary>
    public static bool IsDocumentGeneration =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    /// <summary>
    /// KVKK/güvenlik yapılandırması: Development ve Testing dışında TC şifreleme anahtarı, HMAC anahtarı ve JWT imza anahtarı zorunludur
    /// (yoksa ya da biçimi yanlışsa açılış durur). Demo seed yalnızca Development'ta açılabilir.
    /// </summary>
    public static void EnsureSecurityConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment() && configuration.GetValue<bool>("Seed:Demo:Enabled"))
            throw new InvalidOperationException(
                $"'Seed:Demo:Enabled' yalnızca Development ortamında açılabilir ('{environment.EnvironmentName}' ortamında kapalı olmalı).");

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing") || IsDocumentGeneration) return;

        var nid = configuration.GetSection(Security.NationalIdOptions.Section).Get<Security.NationalIdOptions>() ?? new();
        var jwt = configuration.GetSection(Security.JwtOptions.Section).Get<Security.JwtOptions>() ?? new();

        // appsettings.Development.json'daki (repoda herkese açık) anahtarlar Production'da kullanılamaz.
        var configured = new[] { nid.EncryptionKey, nid.HashKey, jwt.SigningKey }.Concat(nid.RetiredKeys.Values);
        if (configured.Any(v => v is not null && KnownDevelopmentKeys.Contains(v.Trim())))
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında bilinen GELİŞTİRME anahtarı kullanılıyor (appsettings.Development.json değerleri herkese açıktır). " +
                "NationalId__EncryptionKey, NationalId__HashKey ve Jwt__SigningKey için bu ortama özgü, rastgele (base64, 32 bayt) değerler tanımlayın.");
        try
        {
            // Anahtarları gerçekten çözerek biçimi doğrular.
            var protector = new Security.NationalIdProtector(Microsoft.Extensions.Options.Options.Create(nid));
            protector.Decrypt(protector.Encrypt("10000000146"));
            protector.Hash("10000000146");
            jwt.GetKey();
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında güvenlik yapılandırması eksik/hatalı: {ex.Message} " +
                "NationalId__EncryptionKey, NationalId__HashKey ve Jwt__SigningKey ortam değişkenlerini (base64, 32 bayt) tanımlayın.", ex);
        }
    }
}
