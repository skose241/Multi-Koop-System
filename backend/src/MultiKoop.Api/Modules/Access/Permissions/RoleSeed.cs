namespace MultiKoop.Api.Modules.Access.Permissions;

public sealed record RoleSeedDefinition(string Key, string Name, bool ForbidsFinancial, IReadOnlyList<string> Permissions);

/// <summary>
/// Başlangıç izin paketleri (docs/roller-ve-izinler.md matrisi; birebir uyumu birim test korur).
/// Yalnızca EKSİK roller eklenir; var olan rolün izinleri (kullanıcı değiştirmiş olabilir) ezilmez.
/// "Hane sorumlusu" rol değildir: kapsamı aktif sorumluluktan gelir.
/// </summary>
public static class RoleSeed
{
    public const string SystemOwnerKey = "system-owner";

    // Not: statik başlatma sırası metin sırasıdır; bu iki küme Roles'tan ÖNCE tanımlı olmalı.

    /// <summary>
    /// Sistem sahibi rolüne eklenebilecek TÜM izinler (beyaz liste = belgedeki "SS" sütunu; birim test belgeyle karşılaştırır).
    /// Başlangıç paketi de bu kümedir. Hane ekleme/düzenleme ve Excel aktarımı SS'de yoktur (Alınan Kararlar 6).
    /// </summary>
    public static IReadOnlyList<string> SystemOwnerAllowedPermissions { get; } =
    [
        Perm.Households.View, Perm.Households.Deactivate,
        Perm.Users.Manage, Perm.Roles.Manage, Perm.Audit.ViewTechnical,
    ];

    /// <summary>Sistem sahibi rolünden hiçbir zaman çıkarılamayan izinler (sistem yönetilemez hâle gelmesin; Alınan Kararlar 7).</summary>
    public static IReadOnlyList<string> SystemOwnerCorePermissions { get; } = [Perm.Users.Manage, Perm.Roles.Manage];

    public static IReadOnlyList<RoleSeedDefinition> Roles { get; } =
    [
        new("cashier", "Kasiyer", false,
        [
            Perm.Households.ViewBasic, Perm.Credit.SaleCreate, Perm.Advance.Request,
            Perm.Advance.Payout, Perm.Stock.View, Perm.Cash.DayManage, Perm.Cash.MovementCreate, Perm.Cash.ReportView,
        ]),
        new("waterman", "Sucu", false,
        [
            Perm.Households.ViewBasic, Perm.Stock.View, Perm.Water.Request, Perm.Water.Approve,
        ]),
        new("milk-collector", "Süt toplayıcı", false,
        [
            Perm.Households.ViewBasic, Perm.Milk.View, Perm.Milk.Create, Perm.Milk.CorrectOwn,
            Perm.Orders.Create, Perm.Stock.View,
        ]),
        new("machine-operator", "Makine operatörü", false,
        [
            Perm.Households.ViewBasic, Perm.Stock.View, Perm.Machine.Request, Perm.Machine.Approve,
        ]),
        new("warehouse", "Depocu", false,
        [
            Perm.Households.ViewBasic, Perm.Orders.Create, Perm.Stock.View, Perm.Stock.Manage,
        ]),
        new("accounting", "Muhasebe", false,
        [
            Perm.Households.View, Perm.Households.Manage, Perm.Households.Import, Perm.Households.ChangeChannel,
            Perm.Households.OtpQuotaReset, Perm.Ledger.View, Perm.Prices.Manage, Perm.Ledger.OpeningBalanceImport,
            Perm.Settlement.Prepare, Perm.Settlement.PayoutRecord, Perm.Reports.View, Perm.Ledger.EntryReverse,
            Perm.Milk.View, Perm.Milk.CorrectAny, Perm.Milk.RoutesManage, Perm.Advance.Request, Perm.Advance.Approve,
            Perm.Orders.Create, Perm.Stock.View, Perm.Stock.Manage, Perm.Cash.ReportView, Perm.Credit.SaleCreateAnyDate,
        ]),
        new("board", "Yönetim kurulu", false,
        [
            Perm.Households.View, Perm.Households.Deactivate, Perm.Audit.View,
            Perm.Users.FinancialRolesManage, Perm.Roles.FinancialPermissionsManage,
            Perm.Ledger.View, Perm.Settlement.Approve, Perm.Settlement.PeriodSettingsManage, Perm.Reports.View,
            Perm.Milk.View, Perm.Stock.View, Perm.Orders.PeriodsManage, Perm.Reservations.RulesManage, Perm.Cash.ReportView,
        ]),
        new("veterinarian", "Veteriner", false,
        [
            Perm.Households.ViewBasic, Perm.Vet.AnimalsManage, Perm.Vet.RecordsView,
            Perm.Vet.RecordsManage, Perm.Vet.MarkPaid, Perm.Vet.PricesManage, Perm.Vet.CustomersManage, Perm.Vet.ReportsView, Perm.Stock.View,
        ]),
        new(SystemOwnerKey, "Sistem sahibi", true, SystemOwnerAllowedPermissions),
    ];
}
