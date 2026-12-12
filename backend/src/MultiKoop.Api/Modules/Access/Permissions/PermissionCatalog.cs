namespace MultiKoop.Api.Modules.Access.Permissions;

/// <summary>
/// İzin kapsamı (belgedeki ✅ / 👤 / dipnot ayrımı):
/// <see cref="All"/> = ✅ tüm haneler, <see cref="Own"/> = 👤 yalnızca kendi hanesi (kod soneki ".Own"),
/// <see cref="Limited"/> = dipnotlu ✅ (¹ yalnızca ad + üye no; ² yalnızca teknik kayıt) (kod soneki ".Basic" / ".Technical").
/// </summary>
public enum PermissionScope { All, Own, Limited }

/// <param name="Code">İngilizce, kararlı kod (örn. Milk.Record.Create). Kodda yalnızca bu kod kullanılır.</param>
/// <param name="Name">Arayüzde gösterilen Türkçe ad.</param>
/// <param name="Group">Arayüz grubu.</param>
/// <param name="IsFinancial">Mali izin: en az bir mali izin içeren rol "mali rol" sayılır; mali rol, sistem sahibi rolüne sahip kullanıcıya atanamaz.</param>
/// <param name="Scope">Kapsam.</param>
/// <param name="DocRow">docs/roller-ve-izinler.md'deki satır başlığı (belge testi bu bağla karşılaştırır).</param>
/// <param name="ForHouseholdResponsible">Belgedeki "Hane" sütunu: aktif hane sorumlusu olan her kullanıcıya rolsüz verilir
/// (Own kapsamlı izinler her zaman; All kapsamlılar yalnızca bu bayrak açıksa — belgede Hane sütunu ✅ olanlar).</param>
public sealed record PermissionDefinition(
    string Code, string Name, string Group, bool IsFinancial, PermissionScope Scope, string DocRow, bool ForHouseholdResponsible = false);

/// <summary>
/// İzin kataloğu: belgedeki TÜM satırları kapsar (sonraki fazlar da buradaki kodları kullanır).
/// Rol seed'i ve belge testi bu katalogla çalışır. Yeni izin eklemek = buraya satır + belge güncellemesi.
/// </summary>
public static class PermissionCatalog
{
    public const string GroupHouseholds = "Haneler ve Kullanıcılar";
    private const string Ledger = "Cari Hesap, Fiyatlar ve Hakediş";
    private const string Milk = "Süt";
    private const string Vet = "Veteriner";
    private const string Shop = "Alışveriş, Avans, Yem, Gübre/İlaç, Depo";
    private const string Reservation = "Rezervasyon: Su ve Makine";

    private static PermissionDefinition All(string code, string name, string group, string row, bool financial = false, bool everyHouseholdUser = false) =>
        new(code, name, group, financial, PermissionScope.All, row, everyHouseholdUser);
    private static PermissionDefinition Own(string code, string name, string group, string row, bool financial = false) =>
        new(code, name, group, financial, PermissionScope.Own, row, true);
    private static PermissionDefinition Limited(string code, string name, string group, string row, bool financial = false) =>
        new(code, name, group, financial, PermissionScope.Limited, row);

    public static IReadOnlyList<PermissionDefinition> Definitions { get; } = Build();

    private static readonly Dictionary<string, PermissionDefinition> ByCode = Definitions.ToDictionary(p => p.Code, StringComparer.Ordinal);

    public static PermissionDefinition? Find(string code) => ByCode.GetValueOrDefault(code);
    public static bool Exists(string code) => ByCode.ContainsKey(code);
    public static bool IsFinancial(string code) => ByCode.TryGetValue(code, out var p) && p.IsFinancial;

    /// <summary>Aktif hane sorumlusu olan her kullanıcının rolsüz sahip olduğu izinler (belgedeki "Hane" sütunu).</summary>
    public static IReadOnlyCollection<string> HouseholdResponsibleBaseline { get; } =
        Definitions.Where(p => p.ForHouseholdResponsible).Select(p => p.Code).ToArray();

    private static List<PermissionDefinition> Build() =>
    [
        // Haneler ve Kullanıcılar (Faz 1)
        Own(Perm.Households.ViewOwn, "Kendi hanesinin bilgilerini görme", GroupHouseholds, "Hane/üye bilgilerini görme"),
        Limited(Perm.Households.ViewBasic, "Hane seçimi için ad ve üye no görme", GroupHouseholds, "Hane/üye bilgilerini görme"),
        All(Perm.Households.View, "Tüm hane/üye bilgilerini görme", GroupHouseholds, "Hane/üye bilgilerini görme"),
        All(Perm.Households.Manage, "Hane ekleme/düzenleme, sorumlu değişimi", GroupHouseholds, "Hane ekleme/düzenleme, sorumlu değişimi (TC + telefon)"),
        All(Perm.Households.Import, "Excel'den üye içe aktarma", GroupHouseholds, "Excel'den üye içe aktarma"),
        All(Perm.Households.Deactivate, "Haneyi pasifleştirme/aktifleştirme", GroupHouseholds, "Haneyi pasifleştirme"),
        All(Perm.Households.OtpQuotaReset, "Sorumlunun günlük OTP SMS kotasını sıfırlama", GroupHouseholds, "Günlük OTP (SMS) kotasını sıfırlama"),
        Own(Perm.Households.ChangeChannelOwn, "Kendi hanesinin bildirim kanalını değiştirme", GroupHouseholds, "Hane bildirim kanalını değiştirme (Uygulama/SMS)"),
        All(Perm.Households.ChangeChannel, "Hane bildirim kanalını değiştirme", GroupHouseholds, "Hane bildirim kanalını değiştirme (Uygulama/SMS)"),
        All(Perm.Users.Manage, "Kullanıcı açma/pasifleştirme, mali olmayan rol atama", GroupHouseholds, "Kullanıcı açma/pasifleştirme, mali olmayan rol atama"),
        // Mali rol işlemleri yalnızca yönetim kurulunda. İzinlerin kendisi de mali sayılır: taşıyan rol "mali rol" olur
        // ve sistem sahibi rolüne sahip kullanıcıya verilemez.
        All(Perm.Users.FinancialRolesManage, "Mali rol atama/kaldırma", GroupHouseholds, "Mali rol atama/kaldırma", financial: true),
        All(Perm.Roles.Manage, "Rol izin paketlerini düzenleme (mali olmayan izinler)", GroupHouseholds, "Rol izin paketlerini düzenleme (mali olmayan izinler)"),
        All(Perm.Roles.FinancialPermissionsManage, "Rol izin paketlerinde mali izinleri düzenleme", GroupHouseholds, "Rol izin paketlerinde mali izinleri düzenleme", financial: true),
        All(Perm.Audit.View, "İşlem kayıtlarını (audit) görme", GroupHouseholds, "İşlem kayıtlarını (audit) görme"),
        Limited(Perm.Audit.ViewTechnical, "Teknik işlem kayıtlarını görme", GroupHouseholds, "İşlem kayıtlarını (audit) görme"),

        // Cari Hesap, Fiyatlar ve Hakediş (Faz 2)
        Own(Perm.Ledger.ViewOwn, "Kendi hanesinin cari hesap dökümünü görme", Ledger, "Cari hesap dökümünü görme", financial: true),
        All(Perm.Ledger.View, "Cari hesap dökümünü görme", Ledger, "Cari hesap dökümünü görme", financial: true),
        All(Perm.Prices.Manage, "Fiyat ve işlem bedeli girme", Ledger, "Fiyat ve işlem bedeli girme", financial: true),
        All(Perm.Ledger.OpeningBalanceImport, "Açılış bakiyesi içe aktarma", Ledger, "Açılış bakiyesi içe aktarma", financial: true),
        All(Perm.Settlement.Prepare, "Hakedişi hazırlama (taslak)", Ledger, "Hakedişi hazırlama (taslak)", financial: true),
        All(Perm.Settlement.Approve, "Hakedişi onaylama ve dönemi kilitleme", Ledger, "Hakedişi onaylama ve dönemi kilitleme", financial: true),
        All(Perm.Settlement.PayoutRecord, "Çiftçiye ödemeyi kaydetme", Ledger, "Çiftçiye ödemeyi kaydetme", financial: true),
        All(Perm.Reports.View, "Raporlar ve dışa aktarma", Ledger, "Raporlar ve dışa aktarma", financial: true),
        All(Perm.Ledger.EntryReverse, "Cari hesap kaydını ters çevirme (mali düzeltme)", Ledger, "Cari hesap kaydını ters çevirme (mali düzeltme)", financial: true),
        All(Perm.Settlement.PeriodSettingsManage, "Hakediş dönem başlangıç gününü belirleme", Ledger, "Hakediş dönem başlangıç gününü belirleme", financial: true),

        // Süt (Faz 3)
        Own(Perm.Milk.ViewOwn, "Kendi hanesinin süt kayıtlarını görme", Milk, "Süt kayıtlarını görme"),
        All(Perm.Milk.View, "Süt kayıtlarını görme", Milk, "Süt kayıtlarını görme"),
        All(Perm.Milk.Create, "Süt kaydı girme", Milk, "Süt kaydı girme"),
        All(Perm.Milk.CorrectOwn, "Kendi girdiği kaydı aynı gün düzeltme", Milk, "Kendi girdiği kaydı aynı gün düzeltme"),
        All(Perm.Milk.CorrectAny, "Herhangi bir süt kaydını düzeltme (kilitsiz dönemde)", Milk, "Herhangi bir kaydı düzeltme (kilitsiz dönemde)", financial: true),
        All(Perm.Milk.RoutesManage, "Güzergah tanımlama, hane ve toplayıcı atama", Milk, "Güzergah tanımlama, hane ve toplayıcı atama"),

        // Veteriner (Faz 4)
        Own(Perm.Vet.AnimalsViewOwn, "Kendi hayvanlarını görme", Vet, "Hayvan kaydı ve küpe no"),
        All(Perm.Vet.AnimalsManage, "Hayvan kaydı ve küpe no", Vet, "Hayvan kaydı ve küpe no"),
        Own(Perm.Vet.RecordsViewOwn, "Kendi hanesinin veteriner işlemlerini görme", Vet, "Veteriner işlemlerini görme", financial: true),
        All(Perm.Vet.RecordsView, "Veteriner işlemlerini görme", Vet, "Veteriner işlemlerini görme", financial: true),
        All(Perm.Vet.RecordsManage, "Veteriner işlemi girme/düzeltme", Vet, "Veteriner işlemi girme/düzeltme", financial: true),
        All(Perm.Vet.MarkPaid, "Elden ödeme kaydı ve iptali (ödendi/ödenmedi takibi)", Vet, "Ödeme kaydı (elden ödeme)", financial: true),
        All(Perm.Vet.PricesManage, "Veteriner fiyat listesi yönetimi", Vet, "Veteriner fiyat listesi yönetimi", financial: true),
        All(Perm.Vet.CustomersManage, "Üye dışı müşteri kaydı", Vet, "Üye dışı müşteri kaydı", financial: true),
        All(Perm.Vet.ReportsView, "Veteriner gelir takibi", Vet, "Gelir takibi (veteriner)", financial: true),

        // Alışveriş, Avans, Yem, Gübre/İlaç, Depo (Faz 6-7)
        All(Perm.Credit.SaleCreate, "Veresiye satış girme", Shop, "Veresiye satış girme", financial: true),
        All(Perm.Credit.SaleCreateAnyDate, "Veresiye satışı 2 günden eski tarihle girme", Shop, "Veresiye satışı 2 günden eski tarihle girme (açık dönem içinde)", financial: true),
        Own(Perm.Advance.RequestOwn, "Kendi hanesi için avans talebi", Shop, "Avans talebi oluşturma", financial: true),
        All(Perm.Advance.Request, "Avans talebi oluşturma", Shop, "Avans talebi oluşturma", financial: true),
        All(Perm.Advance.Approve, "Avans onaylama", Shop, "Avans onaylama", financial: true),
        All(Perm.Advance.Payout, "Onaylanmış avansı ödeme", Shop, "Onaylanmış avansı ödeme", financial: true),
        All(Perm.Cash.DayManage, "Kasa gününü açma ve kapatma (gün sonu sayımı)", Shop, "Kasa gününü açma ve kapatma (gün sonu sayımı)", financial: true),
        All(Perm.Cash.MovementCreate, "Kasaya elle giriş/çıkış kaydetme", Shop, "Kasaya elle giriş/çıkış kaydetme", financial: true),
        All(Perm.Cash.ReportView, "Kasa günlerini ve hareketlerini görme", Shop, "Kasa günlerini ve hareketlerini görme", financial: true),
        Own(Perm.Orders.CreateOwn, "Kendi hanesi için sipariş oluşturma", Shop, "Yem/gübre/ilaç/depo siparişi oluşturma"),
        All(Perm.Orders.Create, "Yem/gübre/ilaç/depo siparişi oluşturma", Shop, "Yem/gübre/ilaç/depo siparişi oluşturma"),
        All(Perm.Stock.View, "Depo stoğunu görme", Shop, "Depo stoğunu görme", everyHouseholdUser: true),
        All(Perm.Stock.Manage, "Stok giriş/çıkış, teslim edildi işaretleme", Shop, "Stok giriş/çıkış, teslim edildi işaretleme"),
        All(Perm.Orders.PeriodsManage, "Sipariş dönemlerini tanımlama", Shop, "Sipariş dönemlerini tanımlama"),

        // Rezervasyon (Faz 8)
        Own(Perm.Water.RequestOwn, "Kendi hanesi için su rezervasyon talebi", Reservation, "Su rezervasyon talebi"),
        All(Perm.Water.Request, "Su rezervasyon talebi", Reservation, "Su rezervasyon talebi"),
        All(Perm.Water.Approve, "Su talebini onaylama/reddetme, havuz durumu", Reservation, "Su talebini onaylama/reddetme, havuz durumu"),
        Own(Perm.Machine.RequestOwn, "Kendi hanesi için makine hizmet talebi", Reservation, "Makine hizmet talebi"),
        All(Perm.Machine.Request, "Makine hizmet talebi", Reservation, "Makine hizmet talebi"),
        All(Perm.Machine.Approve, "Makine talebini onaylama, kullanım saati girme", Reservation, "Makine talebini onaylama, kullanım saati girme"),
        All(Perm.Reservations.RulesManage, "Kuyu/makine ve sınır kurallarını tanımlama", Reservation, "Kuyu/makine ve sınır kurallarını tanımlama"),
    ];
}

/// <summary>İzin kodu sabitleri (kodda yalnızca bunlar kullanılır; rol adıyla kontrol yapılmaz).</summary>
public static class Perm
{
    public static class Households
    {
        public const string ViewOwn = "Households.View.Own";
        public const string ViewBasic = "Households.View.Basic";
        public const string View = "Households.View";
        public const string Manage = "Households.Manage";
        public const string Import = "Households.Import";
        public const string Deactivate = "Households.Deactivate";
        public const string OtpQuotaReset = "Households.OtpQuota.Reset";
        public const string ChangeChannelOwn = "Households.NotificationChannel.Change.Own";
        public const string ChangeChannel = "Households.NotificationChannel.Change";
    }
    public static class Users
    {
        public const string Manage = "Users.Manage";
        public const string FinancialRolesManage = "Users.FinancialRoles.Manage";
    }
    public static class Roles
    {
        public const string Manage = "Roles.Manage";
        public const string FinancialPermissionsManage = "Roles.FinancialPermissions.Manage";
    }
    public static class Audit
    {
        public const string View = "Audit.View";
        public const string ViewTechnical = "Audit.View.Technical";
    }
    public static class Ledger
    {
        public const string ViewOwn = "Ledger.View.Own";
        public const string View = "Ledger.View";
        public const string OpeningBalanceImport = "Ledger.OpeningBalance.Import";
        public const string EntryReverse = "Ledger.Entry.Reverse";
    }
    public static class Prices { public const string Manage = "Prices.Manage"; }
    public static class Settlement
    {
        public const string Prepare = "Settlement.Prepare";
        public const string Approve = "Settlement.Approve";
        public const string PayoutRecord = "Settlement.Payout.Record";
        public const string PeriodSettingsManage = "Settlement.PeriodSettings.Manage";
    }
    public static class Reports { public const string View = "Reports.View"; }
    public static class Milk
    {
        public const string ViewOwn = "Milk.Record.View.Own";
        public const string View = "Milk.Record.View";
        public const string Create = "Milk.Record.Create";
        public const string CorrectOwn = "Milk.Record.CorrectOwn";
        public const string CorrectAny = "Milk.Record.CorrectAny";
        public const string RoutesManage = "Milk.Routes.Manage";
    }
    public static class Vet
    {
        public const string AnimalsViewOwn = "Vet.Animals.View.Own";
        public const string AnimalsManage = "Vet.Animals.Manage";
        public const string RecordsViewOwn = "Vet.Records.View.Own";
        public const string RecordsView = "Vet.Records.View";
        public const string RecordsManage = "Vet.Records.Manage";
        public const string MarkPaid = "Vet.Records.MarkPaid";
        public const string PricesManage = "Vet.Prices.Manage";
        public const string CustomersManage = "Vet.Customers.Manage";
        public const string ReportsView = "Vet.Reports.View";
    }
    public static class Credit
    {
        public const string SaleCreate = "Credit.Sale.Create";
        public const string SaleCreateAnyDate = "Credit.Sale.CreateAnyDate";
    }
    public static class Advance
    {
        public const string RequestOwn = "Advance.Request.Own";
        public const string Request = "Advance.Request";
        public const string Approve = "Advance.Approve";
        public const string Payout = "Advance.Payout";
    }
    public static class Cash
    {
        public const string DayManage = "Cash.Day.Manage";
        public const string MovementCreate = "Cash.Movement.Create";
        public const string ReportView = "Cash.Report.View";
    }
    public static class Orders
    {
        public const string CreateOwn = "Orders.Create.Own";
        public const string Create = "Orders.Create";
        public const string PeriodsManage = "Orders.Periods.Manage";
    }
    public static class Stock { public const string View = "Stock.View"; public const string Manage = "Stock.Manage"; }
    public static class Water
    {
        public const string RequestOwn = "Water.Request.Own";
        public const string Request = "Water.Request";
        public const string Approve = "Water.Approve";
    }
    public static class Machine
    {
        public const string RequestOwn = "Machine.Request.Own";
        public const string Request = "Machine.Request";
        public const string Approve = "Machine.Approve";
    }
    public static class Reservations { public const string RulesManage = "Reservations.Rules.Manage"; }
}
