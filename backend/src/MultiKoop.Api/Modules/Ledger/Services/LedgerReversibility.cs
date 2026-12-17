using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary>
/// Bir defter kaydının GENEL ters kayıt yoluyla geri alınıp alınamayacağı (dökümdeki <c>canReverse</c>). Sunucudaki ters kayıt kurallarıyla aynı olmalı:
/// ters kayıt satırı, zaten ters çevrilmiş kayıt, dönem devri (önceki dönemin düzeltmesiyle giderilir), avans ödemesi ("ödemeyi geri al" ile)
/// su/makine kullanımı (rezervasyon düzeltmesiyle) ve süt kaydına bağlı satır (süt düzeltmesiyle) genel yolla geri alınamaz.
/// </summary>
public static class LedgerReversibility
{
    public static bool CanReverseGenerally(LedgerCategory category, string sourceModule, bool isReversal, bool alreadyReversed, bool boundToMilkRecord) =>
        !isReversal && !alreadyReversed
        && category != LedgerCategory.CarryOver
        && sourceModule != LedgerSources.Advance
        && sourceModule != LedgerSources.Water // su/makine kullanımı yalnızca rezervasyon düzeltmesi ya da "kullanılmadı" geri almasıyla düzeltilir
        && sourceModule != LedgerSources.Machine
        && !(sourceModule == LedgerSources.Milk && boundToMilkRecord);
}
