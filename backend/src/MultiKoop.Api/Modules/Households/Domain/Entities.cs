using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.Api.Modules.Households.Domain;

public enum HouseholdStatus { Active, Inactive }

/// <summary>Bildirim kanalı tercihi: uygulama içi ya da SMS.</summary>
public enum NotificationChannel { App, Sms }

/// <summary>Hane: cari hesap ve tüm kayıtlar haneye bağlıdır. Tanımlayıcı üye numarasıdır.</summary>
public sealed class Household
{
    public Guid Id { get; set; }

    /// <summary>Alışveriş uygulamasındaki üye numarası (tekil, değişmez).</summary>
    public string MemberNo { get; set; } = "";

    [PersonalData] public string DisplayName { get; set; } = "";

    public HouseholdStatus Status { get; set; } = HouseholdStatus.Active;
    public NotificationChannel NotificationChannel { get; set; } = NotificationChannel.App;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Sorumlu geçmişi: ValidTo null ise aktif. Hane başına tek, kişi başına tek aktif kayıt (DB kısıtı).</summary>
public sealed class HouseholdResponsible
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
}
