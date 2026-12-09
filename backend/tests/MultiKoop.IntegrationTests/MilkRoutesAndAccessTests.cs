using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 3: güzergah, toplayıcı listesi, yetkiler ve IDOR.</summary>
public sealed class MilkRoutesAndAccessTests : MilkTestBase
{
    [DbFact]
    public async Task Routes_are_ordered_one_per_household_and_the_collector_sees_a_minimal_list()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer(); var offRoute = await Farmer();
        var route = await RouteWith("Kuzey", [b.HouseholdId!.Value, a.HouseholdId!.Value, c.HouseholdId!.Value], [Collector]);

        var detail = await Ok(await As(Muh).GetAsync($"/api/milk/routes/{route}"));
        var order = detail.GetProperty("households").EnumerateArray().Select(h => h.GetProperty("householdId").GetGuid()).ToList();
        Assert.Equal([b.HouseholdId!.Value, a.HouseholdId!.Value, c.HouseholdId!.Value], order);
        Assert.Equal([1, 2, 3], detail.GetProperty("households").EnumerateArray().Select(h => h.GetProperty("sortOrder").GetInt32()));

        // yeniden sıralama (liste tamamdır): c çıkar, a başa
        var re = await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/households", new { householdIds = new[] { a.HouseholdId, b.HouseholdId }, moveFromOtherRoutes = false }));
        Assert.Equal([a.HouseholdId!.Value, b.HouseholdId!.Value], re.GetProperty("households").EnumerateArray().Select(h => h.GetProperty("householdId").GetGuid()));
        Assert.Equal(2, re.GetProperty("route").GetProperty("householdCount").GetInt32());

        // bir hane yalnızca bir güzergahta
        var other = (await Ok(await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name = "Güney" }))).GetProperty("id").GetGuid();
        var clash = await As(Muh).PutAsJsonAsync($"/api/milk/routes/{other}/households", new { householdIds = new[] { a.HouseholdId, c.HouseholdId }, moveFromOtherRoutes = false });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Equal(2, await F.WithDb((db, _) => db.MilkRouteHouseholds.CountAsync(x => x.RouteId == route)));
        var moved = await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{other}/households", new { householdIds = new[] { a.HouseholdId, c.HouseholdId }, moveFromOtherRoutes = true }));
        Assert.Equal(2, moved.GetProperty("households").GetArrayLength());
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRouteHouseholds.CountAsync(x => x.RouteId == route)));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRouteHouseholds.CountAsync(x => x.HouseholdId == a.HouseholdId)));
        // yinelenen hane / bilinmeyen hane
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/households", new { householdIds = new[] { b.HouseholdId, b.HouseholdId }, moveFromOtherRoutes = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/households", new { householdIds = new[] { Guid.NewGuid() }, moveFromOtherRoutes = false })).StatusCode);
        // ad tekil
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name = " kuzey " })).StatusCode);

        // toplayıcı: yalnızca kendi güzergahı (Kuzey -> sadece b), kayıt durumuyla
        await Record(Collector, b.HouseholdId!.Value, Today, "Morning", 12m);
        var my = await Ok(await As(Collector).GetAsync("/api/milk/my-route"));
        var routes = my.GetProperty("routes").EnumerateArray().ToList();
        var mine = Assert.Single(routes);
        Assert.Equal("Kuzey", mine.GetProperty("name").GetString());
        var hh = Assert.Single(mine.GetProperty("households").EnumerateArray());
        Assert.Equal(b.HouseholdId, hh.GetProperty("householdId").GetGuid());
        Assert.True(hh.GetProperty("morning").GetProperty("recorded").GetBoolean());
        Assert.Equal(12m, hh.GetProperty("morning").GetProperty("kg").GetDecimal());
        Assert.False(hh.GetProperty("evening").GetProperty("recorded").GetBoolean());
        // asgari bilgi: TC/telefon alanı yok
        var raw = my.GetRawText().ToLowerInvariant();
        Assert.DoesNotContain("nationalid", raw);
        Assert.DoesNotContain("phone", raw);
        Assert.Equal(["householdId", "memberNo", "displayName", "sortOrder", "morning", "evening"], hh.EnumerateObject().Select(p => p.Name));
        // başka toplayıcının listesi boş
        Assert.Empty((await Ok(await As(Collector2).GetAsync("/api/milk/my-route"))).GetProperty("routes").EnumerateArray());
        _ = offRoute;
    }

    [DbFact]
    public async Task Records_are_marked_off_route_by_the_server_based_on_the_collectors_routes()
    {
        var on = await Farmer(); var off = await Farmer();
        await RouteWith("Doğu", [on.HouseholdId!.Value], [Collector]);
        var r1 = await Record(Collector, on.HouseholdId!.Value, Today);
        var r2 = await Record(Collector, off.HouseholdId!.Value, Today);      // arama ile güzergah dışı
        var r3 = await Record(Collector2, on.HouseholdId!.Value, Today, "Evening"); // yedek toplayıcı: bu hane onun güzergahında değil
        Assert.False(r1.GetProperty("isOffRoute").GetBoolean());
        Assert.True(r2.GetProperty("isOffRoute").GetBoolean());
        Assert.True(r3.GetProperty("isOffRoute").GetBoolean());
        // günlük liste: güzergah dışı süzgeci + toplamlar
        var list = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}&offRouteOnly=true"));
        Assert.Equal(2, list.GetProperty("totals").GetProperty("offRouteCount").GetInt32());
    }

    [DbFact]
    public async Task Route_assignment_rules()
    {
        var a = await Farmer();
        var route = (await Ok(await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name = "Batı" }))).GetProperty("id").GetGuid();
        // süt toplama izni olmayan kullanıcı toplayıcı yapılamaz
        var r = await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/collectors", new { userIds = new[] { Cashier.UserId } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        // bir toplayıcının birden çok güzergahı olabilir; güzergahın birden çok toplayıcısı
        var route2 = (await Ok(await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name = "Orta" }))).GetProperty("id").GetGuid();
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/collectors", new { userIds = new[] { Collector.UserId, Collector2.UserId } }));
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route2}/collectors", new { userIds = new[] { Collector.UserId } }));
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}/households", new { householdIds = new[] { a.HouseholdId }, moveFromOtherRoutes = false }));
        var mine = (await Ok(await As(Collector).GetAsync("/api/milk/my-route"))).GetProperty("routes").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();
        Assert.Equal(["Batı", "Orta"], mine);
        // pasif güzergah toplayıcı listesinden düşer, atamalar korunur
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{route}", new { name = "Batı", isActive = false }));
        Assert.Equal(["Orta"], (await Ok(await As(Collector).GetAsync("/api/milk/my-route"))).GetProperty("routes").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRouteHouseholds.CountAsync(x => x.RouteId == route)));
        // atanabilir toplayıcılar ve atama durumu
        var collectors = await Ok(await As(Muh).GetAsync("/api/milk/collectors"));
        Assert.Contains(collectors.EnumerateArray(), c => c.GetProperty("userId").GetGuid() == Collector.UserId);
        Assert.DoesNotContain(collectors.EnumerateArray(), c => c.GetProperty("userId").GetGuid() == Cashier.UserId);
        var assign = await Ok(await As(Muh).GetAsync("/api/milk/route-assignments?unassignedOnly=true&pageSize=100"));
        Assert.DoesNotContain(assign.GetProperty("items").EnumerateArray(), h => h.GetProperty("householdId").GetGuid() == a.HouseholdId);
    }

    [DbFact]
    public async Task Only_accounting_manages_routes()
    {
        var route = (await Ok(await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name = "X" }))).GetProperty("id").GetGuid();
        foreach (var who in new[] { Board, Collector, Ss, Cashier })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/milk/routes")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync("/api/milk/routes", new { name = "Y" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PutAsJsonAsync($"/api/milk/routes/{route}/households", new { householdIds = Array.Empty<Guid>(), moveFromOtherRoutes = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PutAsJsonAsync($"/api/milk/routes/{route}/collectors", new { userIds = Array.Empty<Guid>() })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync("/api/milk/routes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().PostAsJsonAsync("/api/milk/records", Rec(Guid.NewGuid(), Today))).StatusCode);
    }

    [DbFact]
    public async Task Only_collectors_record_and_farmers_see_only_their_own_household()
    {
        var a = await Farmer(); var b = await Farmer();
        var ida = (await Record(Collector, a.HouseholdId!.Value, Today, "Morning", 20m)).GetProperty("id").GetGuid();
        var idb = (await Record(Collector, b.HouseholdId!.Value, Today, "Morning", 30m)).GetProperty("id").GetGuid();

        // kayıt girme: süt toplayıcı (+ geriye dönük sınırdan muaf olması için CorrectAny sahibi muhasebe); diğerleri yasak
        foreach (var who in new[] { a, Board, Ss, Cashier })
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(who, Rec(a.HouseholdId!.Value, Today, "Evening"))).StatusCode);
        foreach (var who in new[] { a, Board, Ss, Cashier })
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync("/api/milk/records/batch", new { items = new[] { Rec(a.HouseholdId!.Value, Today, "Evening") } })).StatusCode);

        // IDOR: çiftçi başkasının kaydı/raporu = 404, kendi hanesi 200
        Assert.Equal(HttpStatusCode.OK, (await As(a).GetAsync($"/api/milk/records/{ida}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(a).GetAsync($"/api/milk/records/{idb}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(a).GetAsync($"/api/milk/households/{a.HouseholdId}/report")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(a).GetAsync($"/api/milk/households/{b.HouseholdId}/report")).StatusCode);
        // çiftçi günlük toplama listesi, güzergah, mutabakat göremez
        Assert.Equal(HttpStatusCode.Forbidden, (await As(a).GetAsync("/api/milk/records")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(a).GetAsync("/api/milk/my-route")).StatusCode);
        // sistem sahibi süt verisi göremez
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Ss).GetAsync("/api/milk/records")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Ss).GetAsync($"/api/milk/records/{ida}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Ss).GetAsync($"/api/milk/households/{a.HouseholdId}/report")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Cashier).GetAsync("/api/milk/records")).StatusCode);
        // toplayıcı, muhasebe ve YK günlük listeyi görür
        foreach (var who in new[] { Collector, Muh, Board })
            Assert.Equal(HttpStatusCode.OK, (await As(who).GetAsync("/api/milk/records")).StatusCode);
    }

    [DbFact]
    public async Task Amounts_are_shown_only_to_those_who_may_see_the_ledger()
    {
        var a = await Farmer();
        var hh = a.HouseholdId!.Value;
        await Record(Collector, hh, Today, "Morning", 20m);
        var evening = (await Record(Collector, hh, Today, "Evening", 10m)).GetProperty("id").GetGuid();
        await Ok(await Correct(Collector, evening, 15m));
        var url = $"/api/milk/households/{hh}/report";

        var asMuh = await Ok(await As(Muh).GetAsync(url));
        Assert.True(asMuh.GetProperty("includesAmounts").GetBoolean());
        Assert.Equal(700m, asMuh.GetProperty("totalAmount").GetDecimal());   // (20 + 15) x 20
        Assert.Equal(35m, asMuh.GetProperty("totalKg").GetDecimal());
        var day = asMuh.GetProperty("days")[0];
        Assert.Equal((20m, 15m, 35m, true), (day.GetProperty("morningKg").GetDecimal(), day.GetProperty("eveningKg").GetDecimal(), day.GetProperty("totalKg").GetDecimal(), day.GetProperty("eveningCorrected").GetBoolean()));

        var asFarmer = await Ok(await As(a).GetAsync(url));
        Assert.Equal(700m, asFarmer.GetProperty("totalAmount").GetDecimal());

        // toplayıcı: yalnızca kg (tutar/fiyat yok)
        var asCollector = await Ok(await As(Collector).GetAsync(url));
        Assert.False(asCollector.GetProperty("includesAmounts").GetBoolean());
        Assert.Equal(JsonValueKind.Null, asCollector.GetProperty("totalAmount").ValueKind);
        Assert.Equal(JsonValueKind.Null, asCollector.GetProperty("days")[0].GetProperty("amount").ValueKind);
        var detail = await Ok(await As(Collector).GetAsync($"/api/milk/records/{evening}"));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("amount").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("unitPrice").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Collector).GetAsync($"/api/ledger/households/{hh}/statement")).StatusCode);

        // tarih aralığı sınırları
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).GetAsync($"{url}?from=2026-01-01&to=2027-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).GetAsync($"{url}?from=2026-05-02&to=2026-05-01")).StatusCode);
    }

    [DbFact]
    public async Task Daily_list_filters_and_totals()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer();
        var route = await RouteWith("Liste", [a.HouseholdId!.Value, b.HouseholdId!.Value], [Collector]);
        await Record(Collector, a.HouseholdId!.Value, Today, "Morning", 10m);
        await Record(Collector, a.HouseholdId!.Value, Today, "Evening", 5m);
        await Record(Collector, b.HouseholdId!.Value, Today, "Morning", 7.5m);
        await Record(Collector, c.HouseholdId!.Value, Today, "Morning", 1m);

        var all = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}"));
        Assert.Equal((4, 23.5m, 18.5m, 5m), (all.GetProperty("totals").GetProperty("recordCount").GetInt32(), all.GetProperty("totals").GetProperty("totalKg").GetDecimal(),
            all.GetProperty("totals").GetProperty("morningKg").GetDecimal(), all.GetProperty("totals").GetProperty("eveningKg").GetDecimal()));
        Assert.Equal(3, all.GetProperty("totals").GetProperty("householdCount").GetInt32()); // 4 kayıt, 3 farklı hane
        var morning = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}&session=Morning"));
        Assert.Equal((3, 3), (morning.GetProperty("totals").GetProperty("recordCount").GetInt32(), morning.GetProperty("totals").GetProperty("householdCount").GetInt32()));
        Assert.Equal(2, (await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}&routeId={route}"))).GetProperty("totals").GetProperty("householdCount").GetInt32());
        Assert.Equal(18.5m, morning.GetProperty("totals").GetProperty("totalKg").GetDecimal());
        var byRoute = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}&routeId={route}"));
        Assert.Equal(22.5m, byRoute.GetProperty("totals").GetProperty("totalKg").GetDecimal());
        Assert.All(byRoute.GetProperty("records").GetProperty("items").EnumerateArray(), i => Assert.Equal("Liste", i.GetProperty("routeName").GetString()));
        // sayfalama toplamları bozmaz
        var paged = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today:yyyy-MM-dd}&pageSize=2"));
        Assert.Equal(2, paged.GetProperty("records").GetProperty("items").GetArrayLength());
        Assert.Equal(23.5m, paged.GetProperty("totals").GetProperty("totalKg").GetDecimal());
        // tutar yok
        Assert.DoesNotContain("amount", all.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("price", all.GetRawText(), StringComparison.OrdinalIgnoreCase);
        // boş gün
        var empty = await Ok(await As(Muh).GetAsync($"/api/milk/records?date={Today.AddDays(-30):yyyy-MM-dd}"));
        Assert.Equal((0, 0), (empty.GetProperty("totals").GetProperty("recordCount").GetInt32(), empty.GetProperty("totals").GetProperty("householdCount").GetInt32()));
    }

    [DbFact]
    public async Task Route_options_expose_only_id_name_and_active_to_milk_viewers_and_route_managers()
    {
        var a = await Farmer();
        var route = await RouteWith("Seçenek", [a.HouseholdId!.Value], [Collector]);
        foreach (var who in new[] { Muh, Board })
        {
            var list = await Ok(await As(who).GetAsync("/api/milk/routes/options"));
            var item = list.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == route);
            Assert.Equal(["id", "isActive", "name"], item.EnumerateObject().Select(p => p.Name).Order().ToArray()); // hane/toplayıcı yok
            Assert.Equal("Seçenek", item.GetProperty("name").GetString());
            Assert.True(item.GetProperty("isActive").GetBoolean());
        }
        foreach (var who in new[] { a, Ss, Cashier })
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/milk/routes/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync("/api/milk/routes/options")).StatusCode);
    }
}
