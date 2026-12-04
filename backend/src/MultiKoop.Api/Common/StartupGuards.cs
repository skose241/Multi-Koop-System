namespace MultiKoop.Api.Common;

public static class StartupGuards
{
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
