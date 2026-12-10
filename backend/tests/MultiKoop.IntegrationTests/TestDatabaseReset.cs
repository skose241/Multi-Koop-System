using System.Runtime.CompilerServices;
using Npgsql;

namespace MultiKoop.IntegrationTests;

/// <summary>
/// Paket başında (assembly yüklenirken, tek sefer) test veritabanını SIFIRLAR: <c>DROP DATABASE ... WITH (FORCE)</c> + yeniden oluşturma; şemayı sonra
/// ilk ApiFactory açılışı migration ile kurar. Böylece önceki koşulardan kalan kullanıcılar/bildirimler (ör. "herkese bildirim" gönderen testlerin
/// çarptığı birikim) sonraki koşuları yavaşlatmaz. Testler yine paylaşılan veritabanında KENDİ verilerine göre süzer (paket içi izolasyon değişmez).
/// GÜVENLİK: veritabanı adı <c>_test</c> ile bitmiyorsa sıfırlama yapılmaz ve hata verilir (dev/production DB'si asla silinmez).
/// Yalnızca <c>MULTIKOOP_TEST_DB</c> tanımlıysa çalışır.
/// </summary>
internal static class TestDatabaseReset
{
    [ModuleInitializer]
    internal static void Run()
    {
        var connectionString = DbFactAttribute.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        var target = new NpgsqlConnectionStringBuilder(connectionString);
        var name = target.Database ?? "";
        if (!name.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Güvenlik: MULTIKOOP_TEST_DB veritabanı adı '_test' ile bitmeli (verilen: '{name}'). Test veritabanı sıfırlanmadı; dev/production veritabanı kullanmayın.");

        var admin = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        using var connection = new NpgsqlConnection(admin.ConnectionString);
        connection.Open();
        var quoted = "\"" + name.Replace("\"", "\"\"") + "\"";
        Exec(connection, $"DROP DATABASE IF EXISTS {quoted} WITH (FORCE)");
        Exec(connection, $"CREATE DATABASE {quoted}");
    }

    private static void Exec(NpgsqlConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
