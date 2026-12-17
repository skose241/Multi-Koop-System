using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary>Cari döküm satır etiketleri (saf; birim testle korunur).</summary>
public static class LedgerLabels
{
    /// <summary>
    /// Kaynağa duyarlı etiket (dökümde): veresiye (Shop) kesintisi "Veresiye alışveriş", avans (Advance) ödemesi "Avans ödemesi";
    /// diğerleri kategori etiketiyle ("Çiftçiye ödeme" Settlement kaynaklı ödemelerde kalır). Ters kayıtta kaynak, düzeltilen kaydın kaynağıdır.
    /// </summary>
    public static string EntryLabel(LedgerCategory c, string sourceModule) => (c, sourceModule) switch
    {
        (LedgerCategory.ModuleCharge, LedgerSources.Shop) => "Veresiye alışveriş",
        (LedgerCategory.Payout, LedgerSources.Advance) => "Avans ödemesi",
        (LedgerCategory.ModuleCharge, LedgerSources.Water) => "Su kullanımı",
        (LedgerCategory.ModuleCharge, LedgerSources.Machine) => "Makine hizmeti",
        _ => CategoryLabel(c),
    };

    public static string CategoryLabel(LedgerCategory c) => c switch
    {
        LedgerCategory.MilkEarning => "Süt alacağı",
        LedgerCategory.ModuleCharge => "Modül kesintisi",
        LedgerCategory.Payout => "Çiftçiye ödeme",
        LedgerCategory.OpeningBalance => "Açılış bakiyesi",
        LedgerCategory.CarryOver => "Önceki dönemden devir",
        _ => c.ToString(),
    };
}
