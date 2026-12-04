namespace MultiKoop.Api.Common;

public static class StartupGuards
{
    /// <summary>Development ve Testing dışında bağlantı metni zorunludur; yoksa açılışta anlaşılır hatayla durur.</summary>
    public static void EnsureConnectionString(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return;
        // Build sırasında OpenAPI üretimi uygulamayı (veritabanına bağlanmadan) başlatır; bu durumda atla.
        if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider") return;
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Default")))
            throw new InvalidOperationException(
                $"'{environment.EnvironmentName}' ortamında veritabanı bağlantı metni tanımlı değil. " +
                "'ConnectionStrings__Default' ortam değişkenini (veya ConnectionStrings:Default ayarını) tanımlayın.");
    }
}
