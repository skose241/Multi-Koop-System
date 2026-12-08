using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace MultiKoop.Api.Common.Security;

/// <summary>
/// İstemci IP'sinin TEK okunduğu yer. Caddy arkasında gerçek IP, yalnızca YAPILANDIRILMIŞ güvenilir vekillerden gelen
/// X-Forwarded-For ile alınır; güvenilmeyen kaynaktan gelen başlık yok sayılır (sahte başlıkla IP değiştirilemez).
/// </summary>
public interface IClientIp
{
    /// <summary>Düz IP (yalnızca bellekte; saklamak/loglamak için <see cref="Hash"/> kullanın).</summary>
    string Address { get; }
    /// <summary>HMAC özeti (saklanan biçim).</summary>
    string Hash { get; }
}

public sealed class ClientIp(IHttpContextAccessor accessor, INationalIdProtector protector) : IClientIp
{
    public string Address => Normalize(accessor.HttpContext?.Connection.RemoteIpAddress);
    public string Hash => protector.Hash("ip:" + Address);

    /// <summary>
    /// Kilit/sınır anahtarı: IPv4 olduğu gibi (IPv4-mapped biçimde), IPv6 /64 önekine indirgenir (bir ev/abonelik genelde /64 alır;
    /// aksi hâlde saldırgan adres döndürerek IP kilidini aşardı).
    /// </summary>
    public static string Normalize(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6 || address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return address.MapToIPv6().ToString();
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 16) return address.ToString();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}

/// <summary>
/// <c>Proxy</c> yapılandırması: <c>KnownProxies</c> (IP listesi) ve <c>KnownNetworks</c> (CIDR listesi). Varsayılan güvenilir loopback
/// listesi TEMİZLENİR: yapılandırma yoksa hiçbir X-Forwarded-* başlığına güvenilmez (ara katman kapatılır).
/// </summary>
public static class ForwardedHeadersSetup
{
    public static void Configure(ForwardedHeadersOptions options, IConfiguration configuration)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1; // yalnızca en yakın güvenilir vekilin eklediği (en sağdaki) değer
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var ip in configuration.GetSection("Proxy:KnownProxies").Get<string[]>() ?? [])
            if (IPAddress.TryParse(ip, out var addr)) options.KnownProxies.Add(addr);
        foreach (var cidr in configuration.GetSection("Proxy:KnownNetworks").Get<string[]>() ?? [])
        {
            var parts = cidr.Split('/');
            if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var prefix) && int.TryParse(parts[1], out var len))
                options.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, len));
        }

        // DİKKAT: ASP.NET Core, hiç güvenilir vekil/ağ tanımlı değilse TÜM X-Forwarded-* başlıklarına güvenir (herkes sahte IP verebilir).
        // Bu yüzden yapılandırma yoksa ara katman tamamen kapatılır.
        if (options.KnownProxies.Count == 0 && options.KnownIPNetworks.Count == 0)
            options.ForwardedHeaders = ForwardedHeaders.None;
    }

    /// <summary>Güvenilir vekil/ağ yapılandırılmış mı (<c>Proxy:KnownProxies</c> ya da <c>Proxy:KnownNetworks</c>).</summary>
    public static bool IsConfigured(IConfiguration configuration) =>
        (configuration.GetSection("Proxy:KnownProxies").Get<string[]>() ?? []).Any(v => IPAddress.TryParse(v, out _))
        || (configuration.GetSection("Proxy:KnownNetworks").Get<string[]>() ?? []).Any(v => v.Contains('/'));

    public const string UnconfiguredWarning =
        "Proxy:KnownProxies / Proxy:KnownNetworks yapılandırılmamış: X-Forwarded-For YOK SAYILIR ve tüm istemciler reverse proxy'nin (Caddy) tek IP'si görünür. " +
        "IP tabanlı kilitler (TC+IP) ve hız sınırı herkesi birlikte etkiler. Production'da zorunludur (örn. Proxy__KnownNetworks__0=<Caddy ağı CIDR>).";
}
