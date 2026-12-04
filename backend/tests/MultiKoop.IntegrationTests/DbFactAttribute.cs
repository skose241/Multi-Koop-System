namespace MultiKoop.IntegrationTests;

/// <summary>MULTIKOOP_TEST_DB tanımlı değilse test atlanır (başarısız olmaz).</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public const string EnvVar = "MULTIKOOP_TEST_DB";
    public static string? ConnectionString => Environment.GetEnvironmentVariable(EnvVar);

    public DbFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            Skip = $"{EnvVar} ortam değişkeni tanımlı değil; entegrasyon testi atlandı.";
    }
}
