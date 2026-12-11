using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 5: toplayıcı paketi (internetsiz toplama) — <c>GET /api/milk/collector-package</c>.</summary>
public sealed class MilkCollectorPackageTests : MilkTestBase
{
    private const string Url = "/api/milk/collector-package";

    private async Task<JsonElement> Package(ApiFactory.TestUser who) => await Ok(await As(who).GetAsync(Url));

    private static List<JsonElement> Records(JsonElement pkg) => pkg.GetProperty("records").EnumerateArray().ToList();

    private static JsonElement RecordOf(JsonElement pkg, string id) => Records(pkg).Single(r => r.GetProperty("id").GetString() == id);

    private Task SetHouseholdStatus(Guid household, HouseholdStatus status) => F.WithDb(async (db, _) =>
    {
        (await db.Households.SingleAsync(h => h.Id == household)).Status = status;
        await db.SaveChangesAsync();
    });

    [DbFact]
    public async Task Only_users_with_the_record_permission_get_the_package()
    {
        var farmer = await Farmer();
        foreach (var who in new[] { farmer, Board, Cashier, Ss })
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Collector).GetAsync(Url)).StatusCode);
    }

    [DbFact]
    public async Task Package_has_settings_and_exposes_no_personal_or_money_fields()
    {
        var a = await Farmer(); var b = await Farmer();
        await RouteWith("Kuzey", [a.HouseholdId!.Value], [Collector]);
        await Record(Collector, a.HouseholdId!.Value, Today);
        await Record(Collector2, b.HouseholdId!.Value, Today);

        var pkg = await Package(Collector);
        Assert.Equal(Today, DateOnly.Parse(pkg.GetProperty("today").GetString()!));
        Assert.InRange((F.Clock.GetUtcNow() - pkg.GetProperty("serverTime").GetDateTimeOffset()).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(5)); // test saati gerçek zamanla akar
        Assert.Equal(2, pkg.GetProperty("maxBackdateDays").GetInt32());
        Assert.Equal(2000m, pkg.GetProperty("maxKgPerSession").GetDecimal());
        Assert.Equal(200, pkg.GetProperty("maxBatchSize").GetInt32());

        foreach (var h in pkg.GetProperty("households").EnumerateArray())
            Assert.Equal(["id", "memberNo", "displayName"], h.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "clientId", "householdId", "memberNo", "displayName", "collectionDate", "session", "kg", "recordedByMe", "isOffRoute", "isCorrected", "canCorrect"],
            Records(pkg)[0].EnumerateObject().Select(p => p.Name));

        // Hane tarafında TC/telefon, kayıt tarafında tutar/fiyat/başkasının kimliği JSON'da hiç yok (ad bile).
        var raw = pkg.GetRawText().ToLowerInvariant();
        foreach (var forbidden in new[] { "nationalid", "tckn", "phone", "amount", "price", "balance", "unitprice", "collectoruserid", "collectorname", "responsible" })
            Assert.DoesNotContain(forbidden, raw);
        Assert.DoesNotContain(Collector2.UserId.ToString(), raw);
        Assert.DoesNotContain(Collector.UserId.ToString(), raw);
    }

    [DbFact]
    public async Task Households_are_all_active_ones_ordered_by_member_no_and_inactive_ones_are_absent()
    {
        var a = await Farmer(); var b = await Farmer(); var gone = await Farmer();
        await SetHouseholdStatus(gone.HouseholdId!.Value, HouseholdStatus.Inactive);
        var pkg = await Package(Collector); // güzergahı yok: yine de tüm aktif haneler gelir
        var list = pkg.GetProperty("households").EnumerateArray().ToList();
        var ids = list.Select(h => h.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(a.HouseholdId!.Value, ids);
        Assert.Contains(b.HouseholdId!.Value, ids);
        Assert.DoesNotContain(gone.HouseholdId!.Value, ids);
        var memberNos = list.Select(h => h.GetProperty("memberNo").GetString()!).ToList();
        Assert.Equal(memberNos.OrderBy(x => x, StringComparer.Ordinal).ToList(), memberNos);
        var activeCount = await F.WithDb((db, _) => db.Households.CountAsync(h => h.Status == HouseholdStatus.Active));
        Assert.Equal(activeCount, list.Count);
        Assert.Empty(pkg.GetProperty("routes").EnumerateArray());
    }

    [DbFact]
    public async Task Routes_keep_their_order_exclude_inactive_households_and_other_collectors_routes()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer(); var d = await Farmer();
        var mine = await RouteWith("Kuzey", [c.HouseholdId!.Value, a.HouseholdId!.Value, b.HouseholdId!.Value], [Collector]);
        await RouteWith("Güney", [d.HouseholdId!.Value], [Collector2]);
        var inactiveRoute = await RouteWith("Eski", [], [Collector]);
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{inactiveRoute}", new { name = "Eski", isActive = false }));
        await SetHouseholdStatus(a.HouseholdId!.Value, HouseholdStatus.Inactive);

        var routes = (await Package(Collector)).GetProperty("routes").EnumerateArray().ToList();
        var route = Assert.Single(routes);
        Assert.Equal(mine, route.GetProperty("id").GetGuid());
        Assert.Equal("Kuzey", route.GetProperty("name").GetString());
        Assert.Equal([c.HouseholdId!.Value, b.HouseholdId!.Value], route.GetProperty("householdIds").EnumerateArray().Select(x => x.GetGuid()));

        var other = (await Package(Collector2)).GetProperty("routes").EnumerateArray().Single();
        Assert.Equal("Güney", other.GetProperty("name").GetString());
        Assert.Equal([d.HouseholdId!.Value], other.GetProperty("householdIds").EnumerateArray().Select(x => x.GetGuid()));
    }

    [DbFact]
    public async Task Records_cover_today_minus_max_backdate_days_for_all_active_households()
    {
        var a = await Farmer(); var b = await Farmer();
        var ha = a.HouseholdId!.Value; var hb = b.HouseholdId!.Value;
        var r0 = await Record(Collector, ha, Today);
        var r2 = await Record(Collector, ha, Today.AddDays(-2));
        var rOther = await Record(Collector2, hb, Today.AddDays(-1));               // güzergah dışı/başka toplayıcı: yine görünür
        var r3 = await Ok(await Post(Muh, Rec(ha, Today.AddDays(-3))));             // bugün-3: yalnızca muhasebe girebilir
        var r3Id = r3.GetProperty("record").GetProperty("id").GetString();

        var pkg = await Package(Collector);
        var ids = Records(pkg).Select(r => r.GetProperty("id").GetString()).ToList();
        Assert.Contains(r0.GetProperty("id").GetString(), ids);
        Assert.Contains(r2.GetProperty("id").GetString(), ids);           // bugün-2 var
        Assert.Contains(rOther.GetProperty("id").GetString(), ids);
        Assert.DoesNotContain(r3Id, ids);                                 // bugün-3 yok
        Assert.Equal(3, ids.Count);
        // geçerli değer + sunucu kaydı
        Assert.Equal(23.5m, RecordOf(pkg, r0.GetProperty("id").GetString()!).GetProperty("kg").GetDecimal());
    }

    [DbFact]
    public async Task Records_of_inactive_households_appear_only_when_the_caller_recorded_them()
    {
        var a = await Farmer(); var b = await Farmer();
        var mine = await Record(Collector, a.HouseholdId!.Value, Today);
        var theirs = await Record(Collector2, b.HouseholdId!.Value, Today);
        await SetHouseholdStatus(a.HouseholdId!.Value, HouseholdStatus.Inactive);
        await SetHouseholdStatus(b.HouseholdId!.Value, HouseholdStatus.Inactive);

        var pkg = await Package(Collector);
        var own = RecordOf(pkg, mine.GetProperty("id").GetString()!);
        var info = await F.WithDb((db, _) => db.Households.AsNoTracking().Where(h => h.Id == a.HouseholdId).Select(h => new { h.MemberNo, h.DisplayName }).SingleAsync());
        Assert.Equal(info.MemberNo, own.GetProperty("memberNo").GetString());
        Assert.Equal(info.DisplayName, own.GetProperty("displayName").GetString());
        Assert.DoesNotContain(Records(pkg), r => r.GetProperty("id").GetString() == theirs.GetProperty("id").GetString());
        Assert.DoesNotContain(pkg.GetProperty("households").EnumerateArray(), h => h.GetProperty("id").GetGuid() == a.HouseholdId);
    }

    [DbFact]
    public async Task RecordedByMe_and_clientId_are_only_set_on_the_callers_own_records()
    {
        var a = await Farmer(); var b = await Farmer();
        var clientMine = Guid.NewGuid(); var clientTheirs = Guid.NewGuid();
        var mine = await Record(Collector, a.HouseholdId!.Value, Today, clientId: clientMine);
        var theirs = await Record(Collector2, b.HouseholdId!.Value, Today, clientId: clientTheirs);

        var pkg = await Package(Collector);
        var m = RecordOf(pkg, mine.GetProperty("id").GetString()!);
        Assert.True(m.GetProperty("recordedByMe").GetBoolean());
        Assert.Equal(clientMine, m.GetProperty("clientId").GetGuid());
        var t = RecordOf(pkg, theirs.GetProperty("id").GetString()!);
        Assert.False(t.GetProperty("recordedByMe").GetBoolean());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("clientId").ValueKind);
        Assert.DoesNotContain(clientTheirs.ToString(), pkg.GetRawText());
    }

    [DbFact]
    public async Task IsOffRoute_IsCorrected_and_effective_kg_are_reported()
    {
        var on = await Farmer(); var off = await Farmer();
        await RouteWith("Doğu", [on.HouseholdId!.Value], [Collector]);
        var r1 = await Record(Collector, on.HouseholdId!.Value, Today, "Morning", 10m);
        var r2 = await Record(Collector, off.HouseholdId!.Value, Today, "Morning", 20m);
        await Ok(await Correct(Collector, r1.GetProperty("id").GetGuid(), 11.5m));

        var pkg = await Package(Collector);
        var p1 = RecordOf(pkg, r1.GetProperty("id").GetString()!);
        Assert.False(p1.GetProperty("isOffRoute").GetBoolean());
        Assert.True(p1.GetProperty("isCorrected").GetBoolean());
        Assert.Equal(11.5m, p1.GetProperty("kg").GetDecimal());
        var p2 = RecordOf(pkg, r2.GetProperty("id").GetString()!);
        Assert.True(p2.GetProperty("isOffRoute").GetBoolean());
        Assert.False(p2.GetProperty("isCorrected").GetBoolean());
    }

    [DbFact]
    public async Task CanCorrect_matches_the_record_detail_endpoint_for_own_other_and_yesterdays_records()
    {
        var a = await Farmer(); var b = await Farmer();
        var own = await Record(Collector, a.HouseholdId!.Value, Today);
        var others = await Record(Collector2, b.HouseholdId!.Value, Today);
        NextTurkeyDay(); // artık hepsi "dün girildi": toplayıcı bugün düzeltemez

        var fresh = await Record(Collector, a.HouseholdId!.Value, Today, "Evening"); // bugün girilen kendi kaydı

        var pkg = await Package(Collector);
        Assert.True(RecordOf(pkg, fresh.GetProperty("id").GetString()!).GetProperty("canCorrect").GetBoolean());
        Assert.False(RecordOf(pkg, others.GetProperty("id").GetString()!).GetProperty("canCorrect").GetBoolean());
        Assert.False(RecordOf(pkg, own.GetProperty("id").GetString()!).GetProperty("canCorrect").GetBoolean());     // dün girilen, dün toplanan

        // her kayıt için ayrıntı ucuyla aynı sonuç
        foreach (var rec in Records(pkg))
        {
            var detail = await Ok(await As(Collector).GetAsync($"/api/milk/records/{rec.GetProperty("id").GetString()}"));
            Assert.Equal(detail.GetProperty("canCorrect").GetBoolean(), rec.GetProperty("canCorrect").GetBoolean());
        }
    }

    [DbFact]
    public async Task CanCorrect_is_true_for_a_todays_own_record_and_false_for_someone_elses()
    {
        var a = await Farmer(); var b = await Farmer();
        var own = await Record(Collector, a.HouseholdId!.Value, Today);
        var theirs = await Record(Collector2, b.HouseholdId!.Value, Today);
        var pkg = await Package(Collector);
        Assert.True(RecordOf(pkg, own.GetProperty("id").GetString()!).GetProperty("canCorrect").GetBoolean());
        Assert.False(RecordOf(pkg, theirs.GetProperty("id").GetString()!).GetProperty("canCorrect").GetBoolean());
    }

    [DbFact]
    public async Task CanCorrect_is_false_in_a_closed_period_and_matches_the_detail_endpoint()
    {
        // Hem toplama (Create) hem muhasebe (CorrectAny) izni olan kullanıcı: kapalı dönem dışında her kaydı düzeltir.
        var both = await F.CreateUser(["milk-collector", "accounting"]);
        var a = await Farmer(); var b = await Farmer();
        await Record(Collector, a.HouseholdId!.Value, Today);           // dönemi oluşturur
        var p1 = (await Periods()).Single();
        var endNoon = TurkeyTime.StartOfDay(p1.EndDate).AddHours(12);
        if (endNoon > F.Clock.GetUtcNow()) F.Clock.Advance(endNoon - F.Clock.GetUtcNow());
        var inClosing = await Record(Collector, b.HouseholdId!.Value, Today, "Evening"); // dönemin son günü
        var draft = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));
        var inNew = await Record(Collector, a.HouseholdId!.Value, Today, "Morning");      // yeni (açık) dönem

        var pkg = await Package(both);
        var closed = RecordOf(pkg, inClosing.GetProperty("id").GetString()!);
        var open = RecordOf(pkg, inNew.GetProperty("id").GetString()!);
        Assert.False(closed.GetProperty("canCorrect").GetBoolean());
        Assert.True(open.GetProperty("canCorrect").GetBoolean());
        foreach (var rec in Records(pkg))
        {
            var detail = await Ok(await As(both).GetAsync($"/api/milk/records/{rec.GetProperty("id").GetString()}"));
            Assert.Equal(detail.GetProperty("canCorrect").GetBoolean(), rec.GetProperty("canCorrect").GetBoolean());
        }
    }
}
