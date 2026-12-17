using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Reservations.Domain;
using Npgsql;

namespace MultiKoop.IntegrationTests;

public sealed class ReservationDefinitionTests : Faz8TestBase
{
    [DbFact]
    public async Task Rules_manager_defines_pools_wells_and_machines_and_others_cannot()
    {
        var farmer = await Farmer();
        var pool = await NewPool("Havuz-A");
        var well = await NewWell(pool, "Kuyu 1");
        var machine = await NewMachine(name: "Traktör 1");

        Assert.Equal(HttpStatusCode.Forbidden, (await As(Waterman).PostAsJsonAsync("/api/reservations/pools", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).PostAsJsonAsync("/api/reservations/resources", new { kind = "Well", name = "Y", poolId = pool })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Operator).PutAsJsonAsync($"/api/reservations/resources/{machine}", new { name = "Z", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Board).PostAsJsonAsync("/api/reservations/pools", new { name = "Havuz-A" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Well", name = "Kuyu 1", poolId = pool })).StatusCode);
        // kuyu havuzsuz, makine havuzlu, kuyuya özel sınır, adım dışı sınır: geçersiz
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Well", name = "Havuzsuz" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Machine", name = "M", poolId = pool })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Well", name = "Sınırlı", poolId = pool, maxHours = 3m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Machine", name = "Tuhaf", maxHours = 2.25m })).StatusCode);

        // çiftçi listesi: havuz durumu, geçerli saat ücreti ve sınırlar
        var list = await Ok(await As(farmer).GetAsync("/api/reservations/resources"));
        var w = list.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == well);
        Assert.Equal("Sufficient", w.GetProperty("poolWaterStatus").GetString());
        Assert.Equal(100m, w.GetProperty("currentHourlyPrice").GetDecimal());
        Assert.Equal(4m, w.GetProperty("maxHours").GetDecimal());
        Assert.Equal(240, w.GetProperty("minGapHours").GetInt32());
        var m = list.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == machine);
        Assert.Equal(JsonValueKind.Null, m.GetProperty("maxHours").ValueKind); // makinede sınır isteğe bağlı: yok
        Assert.Equal(50m, m.GetProperty("currentHourlyPrice").GetDecimal()); // her makinenin kendi ücreti (yardımcı 50 girer)

        // makineye kendi fiyat kalemi açıldı (saat; Machine); kuyular ortak "water" kalemini kullanır
        var item = await F.WithDb((db, _) => db.ReservationResources.Where(r => r.Id == machine).Join(db.PriceItems, r => r.PriceItemId, i => i.Id, (_, i) => i).SingleAsync());
        Assert.Equal(LedgerSources.Machine, item.Module);
        Assert.StartsWith("machine-", item.Code);
        Assert.Equal("water", await PriceCodeOf(well));
    }

    [DbFact]
    public async Task Resources_are_deactivated_not_deleted_and_inactive_ones_take_no_requests()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var upd = await Ok(await As(Board).PutAsJsonAsync($"/api/reservations/resources/{well}", new { name = "Kuyu pasif", isActive = false }));
        Assert.False(upd.GetProperty("isActive").GetBoolean());
        Assert.DoesNotContain((await Ok(await As(farmer).GetAsync("/api/reservations/resources"))).EnumerateArray(), e => e.GetProperty("id").GetGuid() == well);
        Assert.Equal("resource_inactive", await ErrorCode(await Req(farmer, well, At(1, "10:00"), At(1, "12:00"))));
        Assert.Equal(HttpStatusCode.NotFound, (await Req(farmer, Guid.NewGuid(), At(1, "10:00"), At(1, "12:00"))).StatusCode);
    }

    [DbFact]
    public async Task Machine_limits_are_optional_and_can_be_cleared()
    {
        var farmer = await Farmer();
        var machine = await NewMachine(6m, 24);
        var shown = (await Ok(await As(farmer).GetAsync("/api/reservations/resources?kind=Machine"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == machine);
        Assert.Equal((6m, 24), (shown.GetProperty("maxHours").GetDecimal(), shown.GetProperty("minGapHours").GetInt32()));
        var cleared = await Ok(await As(Board).PutAsJsonAsync($"/api/reservations/resources/{machine}", new { name = "Sınırsız", isActive = true, maxHours = (decimal?)null, minGapHours = (int?)null }));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("maxHours").ValueKind);
    }

    [DbFact]
    public async Task Settings_are_visible_to_everyone_and_only_the_board_changes_them()
    {
        var farmer = await Farmer();
        var s = await Ok(await As(farmer).GetAsync("/api/reservations/settings"));
        Assert.Equal((4m, 240, 30, 12), (s.GetProperty("waterMaxHours").GetDecimal(), s.GetProperty("waterMinGapHours").GetInt32(), s.GetProperty("horizonDays").GetInt32(), s.GetProperty("farmerCancelHoursBefore").GetInt32()));
        var valid = new { waterMaxHours = 6m, waterMinGapHours = 48, horizonDays = 14, farmerCancelHoursBefore = 6 };
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Waterman).PutAsJsonAsync("/api/reservations/settings", valid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/reservations/settings", new { waterMaxHours = 0.5m, waterMinGapHours = 48, horizonDays = 14, farmerCancelHoursBefore = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/reservations/settings", new { waterMaxHours = 6m, waterMinGapHours = 48, horizonDays = 0, farmerCancelHoursBefore = 6 })).StatusCode);
        await Ok(await As(Board).PutAsJsonAsync("/api/reservations/settings", valid));

        var well = await NewWell();
        await Ok(await Req(farmer, well, At(1, "10:00"), At(1, "16:00"))); // 6 saat artık serbest
        Assert.Equal("reservation_invalid_time", await ErrorCode(await Req(farmer, well, At(15, "10:00"), At(15, "12:00")))); // 14 gün penceresi
        Assert.Equal("reservation_min_gap", await ErrorCode(await Req(farmer, well, At(2, "10:00"), At(2, "12:00")))); // 48 saat
    }
}

public sealed class ReservationRequestTests : Faz8TestBase
{
    [DbFact]
    public async Task Request_is_pending_idempotent_by_client_id_even_when_sent_in_parallel()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var cid = Guid.NewGuid();
        var first = await Ok(await Req(farmer, well, At(1, "10:00"), At(1, "12:00"), clientId: cid));
        Assert.False(first.GetProperty("alreadyExisted").GetBoolean());
        var r = first.GetProperty("reservation");
        Assert.Equal(("Pending", "Well", 2m), (r.GetProperty("status").GetString(), r.GetProperty("kind").GetString(), r.GetProperty("hours").GetDecimal()));
        Assert.False(r.GetProperty("requestedOnBehalf").GetBoolean());
        var again = await Ok(await Req(farmer, well, At(1, "10:00"), At(1, "12:00"), clientId: cid));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(r.GetProperty("id").GetGuid(), again.GetProperty("reservation").GetProperty("id").GetGuid());

        var other = await Farmer();
        var cid2 = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Req(other, well, At(3, "10:00"), At(3, "12:00"), clientId: cid2)));
        Assert.All(results, x => Assert.True(x.IsSuccessStatusCode));
        Assert.Equal(1, await F.WithDb((db, _) => db.Reservations.CountAsync(x => x.ClientId == cid2)));
    }

    [DbFact]
    public async Task Slot_must_be_half_hour_stepped_at_least_one_hour_not_past_and_within_the_horizon_but_may_cross_midnight()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        foreach (var (s, e) in new[]
                 {
                     (At(1, "10:15"), At(1, "12:00")), // adım dışı
                     (At(1, "10:00"), At(1, "11:45")),
                     (At(1, "10:00"), At(1, "10:30")), // 1 saatten kısa
                     (At(1, "12:00"), At(1, "10:00")), // ters
                     (At(0, "05:00"), At(0, "07:00")), // geçmiş (saat D0 06:00'da)
                     (At(31, "10:00"), At(31, "12:00")), // 30 günden ileri
                     (At(1, "10:00"), At(2, "11:00")), // 25 saat
                 })
        {
            var res = await Req(farmer, well, s, e);
            Assert.True(res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, $"{s:o}-{e:o}: {res.StatusCode}");
        }

        var night = await Ok(await Req(farmer, well, At(1, "22:00"), At(2, "01:30"))); // gece yarısını aşan 3,5 saat
        Assert.Equal(3.5m, night.GetProperty("reservation").GetProperty("hours").GetDecimal());
        await Ok(await Req(await Farmer(), well, At(2, "02:30"), At(2, "03:30"))); // geceden hemen sonra serbest
    }

    [DbFact]
    public async Task Pending_requests_hold_the_slot_with_half_open_ranges_and_rejection_frees_it()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer();
        var well = await NewWell();
        var first = await Pending(a, well, At(1, "10:00"), At(1, "13:00"));
        Assert.Equal("reservation_conflict", await ErrorCode(await Req(b, well, At(1, "12:00"), At(1, "14:00"))));
        Assert.Equal("reservation_conflict", await ErrorCode(await Req(b, well, At(1, "09:00"), At(1, "10:30"))));
        Assert.Equal("reservation_conflict", await ErrorCode(await Req(b, well, At(1, "10:30"), At(1, "11:30")))); // içinde
        await Ok(await Req(b, well, At(1, "13:00"), At(1, "15:00"))); // [) : bitiş = sonraki başlangıç serbest
        await Ok(await Req(c, await NewWell(), At(1, "10:00"), At(1, "13:00"))); // başka kuyu serbest

        Assert.Equal("Rejected", (await Ok(await Act(Waterman, first, "reject", new { reason = "bakım var" }))).GetProperty("status").GetString());
        await Ok(await Req(c, well, At(1, "10:00"), At(1, "13:00"))); // red saati serbest bıraktı
    }

    [DbFact]
    public async Task Parallel_requests_for_the_same_slot_create_exactly_one_reservation()
    {
        var well = await NewWell();
        var farmers = new List<ApiFactory.TestUser>();
        for (var i = 0; i < 8; i++) farmers.Add(await Farmer());
        var results = await Task.WhenAll(farmers.Select(f => Req(f, well, At(2, "10:00"), At(2, "13:00"))));
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        foreach (var r in results.Where(r => !r.IsSuccessStatusCode))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("reservation_conflict", await ErrorCode(r));
        }
        Assert.Equal(1, await F.WithDb((db, _) => db.Reservations.CountAsync(x => x.ResourceId == well)));
    }

    [DbFact]
    public async Task Water_maximum_hours_cannot_be_exceeded_by_the_farmer_but_staff_can_with_a_reason_and_it_is_flagged()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        await Ok(await Req(await Farmer(), well, At(2, "10:00"), At(2, "14:00"))); // tam 4 saat serbest

        var denied = await Req(farmer, well, At(1, "10:00"), At(1, "15:00"));
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        var body = await Body(denied);
        Assert.Equal("reservation_max_duration", body.GetProperty("code").GetString());
        Assert.False(body.GetProperty("canOverride").GetBoolean());
        Assert.Equal("reservation_max_duration", await ErrorCode(await Req(farmer, well, At(1, "10:00"), At(1, "15:00"), overrideReason: "çiftçi gerekçe yazsa da aşamaz")));

        var noReason = await Body(await Req(Waterman, well, At(1, "10:00"), At(1, "15:00"), farmer.HouseholdId));
        Assert.True(noReason.GetProperty("canOverride").GetBoolean());
        var ok = await Ok(await Req(Waterman, well, At(1, "10:00"), At(1, "15:00"), farmer.HouseholdId, "Büyük tarla, köy toplantısında karar verildi"));
        var id = ok.GetProperty("reservation").GetProperty("id").GetGuid();
        var staffView = (await Ok(await As(Waterman).GetAsync($"/api/reservations/requests/{id}"))).GetProperty("reservation");
        Assert.True(staffView.GetProperty("exceededLimit").GetBoolean());
        Assert.False(staffView.GetProperty("exceededForSelf").GetBoolean());
        Assert.Equal("Büyük tarla, köy toplantısında karar verildi", staffView.GetProperty("exceedReason").GetString());
        Assert.True(staffView.GetProperty("requestedOnBehalf").GetBoolean());
        // çiftçi aşım bilgisini görmez
        var farmerView = (await Ok(await As(farmer).GetAsync($"/api/reservations/requests/{id}"))).GetProperty("reservation");
        Assert.NotEqual(JsonValueKind.True, farmerView.GetProperty("exceededLimit").ValueKind);
        Assert.Equal(JsonValueKind.Null, farmerView.GetProperty("exceedReason").ValueKind);

        var exceeded = await Ok(await As(Waterman).GetAsync("/api/reservations/requests?exceededOnly=true"));
        Assert.Equal(id, Assert.Single(exceeded.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.True((await Ok(await As(Waterman).GetAsync("/api/reservations/requests"))).GetProperty("totalCount").GetInt32() > 1);
    }

    [DbFact]
    public async Task A_worker_who_is_also_a_household_cannot_exceed_through_the_own_path_and_is_flagged_as_self_when_exceeding_as_staff()
    {
        var ws = await F.CreateUser(["waterman"], withHousehold: true);
        var well = await NewWell();
        var viaOwn = await Req(ws, well, At(1, "10:00"), At(1, "15:00")); // hane verilmedi: çiftçi yolu, aşılamaz
        Assert.Equal(HttpStatusCode.Conflict, viaOwn.StatusCode);
        Assert.False((await Body(viaOwn)).GetProperty("canOverride").GetBoolean());
        Assert.Equal("reservation_max_duration", await ErrorCode(await Req(ws, well, At(1, "10:00"), At(1, "15:00"), overrideReason: "gerekçe")));

        var staffPath = await Ok(await Req(ws, well, At(1, "10:00"), At(1, "15:00"), ws.HouseholdId, "kendi tarlam için gerekli"));
        var r = staffPath.GetProperty("reservation");
        Assert.True(r.GetProperty("exceededLimit").GetBoolean());
        Assert.True(r.GetProperty("exceededForSelf").GetBoolean()); // kendi hanesi için aştı: ayrıca "kendi talebi" işareti
    }

    [DbFact]
    public async Task Minimum_gap_is_measured_in_both_directions_per_household_and_well_and_ignores_cancelled_ones()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var first = await Pending(farmer, well, At(1, "10:00"), At(1, "12:00")); // bitiş 1. gün 12:00 -> sonraki en erken 11. gün 12:00
        Assert.Equal("reservation_min_gap", await ErrorCode(await Req(farmer, well, At(10, "10:00"), At(10, "12:00"))));
        Assert.Equal("reservation_min_gap", await ErrorCode(await Req(farmer, well, At(11, "10:00"), At(11, "12:00")))); // 2 saat eksik
        await Ok(await Req(farmer, well, At(11, "12:00"), At(11, "14:00"))); // tam 10 gün sonra serbest (bekleyen de sayılır)

        // başka hane ve başka kuyu etkilenmez
        await Ok(await Req(await Farmer(), well, At(2, "10:00"), At(2, "12:00")));
        await Ok(await Req(farmer, await NewWell(), At(2, "10:00"), At(2, "12:00")));

        // İLERİ yön: başka hane 20. günde bir rezervasyon tutuyor; öncesine yakın yeni talep reddedilir
        var f2 = await Farmer();
        await Pending(f2, well, At(20, "10:00"), At(20, "12:00"));
        await Ok(await Req(f2, well, At(9, "10:00"), At(9, "12:00"))); // 9. gün 12:00 + 10 gün = 19. gün 12:00 <= 20. gün 10:00
        var f3 = await Farmer();
        await Pending(f3, well, At(25, "10:00"), At(25, "12:00"));
        Assert.Equal("reservation_min_gap", await ErrorCode(await Req(f3, well, At(16, "14:00"), At(16, "16:00")))); // 16. gün 16:00 + 10 gün > 25. gün 10:00

        // iptal edilen saymaz
        await Ok(await Act(farmer, first, "cancel"));
        await Ok(await Req(farmer, well, At(1, "10:00"), At(1, "12:00")));
    }

    [DbFact]
    public async Task Parallel_requests_by_the_same_household_cannot_break_the_minimum_gap()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var results = await Task.WhenAll(new[] { 3, 5, 7, 9 }.Select(d => Req(farmer, well, At(d, "10:00"), At(d, "12:00"))));
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        foreach (var r in results.Where(x => !x.IsSuccessStatusCode)) Assert.Equal("reservation_min_gap", await ErrorCode(r));
        Assert.Equal(1, await F.WithDb((db, _) => db.Reservations.CountAsync(x => x.HouseholdId == farmer.HouseholdId)));
    }

    [DbFact]
    public async Task Staff_gap_override_needs_a_reason_and_machine_limits_apply_only_when_set()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        await Ok(await Req(farmer, well, At(1, "10:00"), At(1, "12:00")));
        var denied = await Body(await Req(Waterman, well, At(3, "10:00"), At(3, "12:00"), farmer.HouseholdId));
        Assert.Equal(("reservation_min_gap", true), (denied.GetProperty("code").GetString(), denied.GetProperty("canOverride").GetBoolean()));
        var forced = await Ok(await Req(Waterman, well, At(3, "10:00"), At(3, "12:00"), farmer.HouseholdId, "acil sulama"));
        Assert.True(forced.GetProperty("reservation").GetProperty("exceededLimit").GetBoolean());

        // sınırsız makine: 10 saat ve aynı gün tekrar serbest
        var free = await NewMachine();
        await Ok(await Req(farmer, free, At(1, "06:00"), At(1, "16:00")));
        await Ok(await Req(farmer, free, At(1, "16:00"), At(1, "18:00")));
        // sınırlı makine: en çok 3 saat ve iki iş arası 24 saat
        var limited = await NewMachine(3m, 24);
        Assert.Equal("reservation_max_duration", await ErrorCode(await Req(farmer, limited, At(1, "06:00"), At(1, "10:00"))));
        await Ok(await Req(farmer, limited, At(1, "06:00"), At(1, "09:00")));
        Assert.Equal("reservation_min_gap", await ErrorCode(await Req(farmer, limited, At(2, "06:00"), At(2, "08:00"))));
        await Ok(await Req(farmer, limited, At(2, "09:00"), At(2, "11:00")));
        // makine personeli (Machine.Request) gerekçeyle aşar
        var staff = await Ok(await Req(Operator, limited, At(5, "06:00"), At(5, "11:00"), farmer.HouseholdId, "ağır iş"));
        Assert.True(staff.GetProperty("reservation").GetProperty("exceededLimit").GetBoolean());
    }

    [DbFact]
    public async Task Water_status_none_blocks_new_requests_and_approvals_but_keeps_existing_approved_ones_and_lists_them()
    {
        var pool = await NewPool("Havuz Z");
        var well = await NewWell(pool);
        var otherWell = await NewWell();
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer();
        var approved = await ApprovedWell(a, well, At(2, "10:00"), At(2, "12:00"));
        var pending = await Pending(b, well, At(3, "10:00"), At(3, "12:00"));

        Assert.Equal(HttpStatusCode.Forbidden, (await As(c).PostAsJsonAsync($"/api/reservations/pools/{pool}/status", new { status = "None" })).StatusCode);
        var set = await Ok(await As(Waterman).PostAsJsonAsync($"/api/reservations/pools/{pool}/status", new { status = "None", note = "Su bitti" }));
        Assert.Equal("None", set.GetProperty("waterStatus").GetString());

        Assert.Equal("water_unavailable", await ErrorCode(await Req(c, well, At(4, "10:00"), At(4, "12:00"))));
        Assert.Equal("water_unavailable", await ErrorCode(await Act(Waterman, pending, "approve")));
        await Ok(await Req(c, otherWell, At(4, "10:00"), At(4, "12:00"))); // başka havuz etkilenmez
        await Ok(await Req(c, await NewMachine(), At(4, "10:00"), At(4, "12:00"))); // makine etkilenmez
        Assert.Equal(ReservationStatus.Approved, (await Res(approved)).Status); // önceden onaylı kendiliğinden iptal olmaz

        var affected = await Ok(await As(Waterman).GetAsync($"/api/reservations/pools/{pool}/affected-reservations"));
        Assert.Contains(affected.EnumerateArray(), x => x.GetProperty("id").GetGuid() == approved);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(c).GetAsync($"/api/reservations/pools/{pool}/affected-reservations")).StatusCode);

        await Ok(await As(Waterman).PostAsJsonAsync($"/api/reservations/pools/{pool}/status", new { status = "Low" }));
        await Ok(await Act(Waterman, pending, "approve"));
        var history = await Ok(await As(Waterman).GetAsync($"/api/reservations/pools/{pool}/status-history"));
        var items = history.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(new[] { "Low", "None" }, items.Take(2).Select(x => x.GetProperty("status").GetString()));
        Assert.Equal("Su bitti", items[1].GetProperty("note").GetString());
        Assert.Equal("Low", (await Ok(await As(c).GetAsync("/api/reservations/pools"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == pool).GetProperty("waterStatus").GetString());
    }

    [DbFact]
    public async Task Households_must_be_active_and_the_two_request_paths_follow_the_permissions()
    {
        var farmer = await Farmer();
        var other = await Farmer();
        var well = await NewWell();
        var machine = await NewMachine();
        Assert.Equal(HttpStatusCode.Forbidden, (await Req(farmer, well, At(1, "10:00"), At(1, "12:00"), other.HouseholdId)).StatusCode); // başkası adına
        Assert.Equal(HttpStatusCode.BadRequest, (await Req(Waterman, well, At(1, "10:00"), At(1, "12:00"))).StatusCode); // personel hane vermeli
        Assert.Equal(HttpStatusCode.Forbidden, (await Req(Waterman, machine, At(1, "10:00"), At(1, "12:00"), farmer.HouseholdId)).StatusCode); // kuyu personeli makine talebi açamaz
        Assert.Equal(HttpStatusCode.Forbidden, (await Req(Operator, well, At(1, "10:00"), At(1, "12:00"), farmer.HouseholdId)).StatusCode);

        var onBehalf = await Ok(await Req(Waterman, well, At(1, "10:00"), At(1, "12:00"), farmer.HouseholdId));
        Assert.True(onBehalf.GetProperty("reservation").GetProperty("requestedOnBehalf").GetBoolean());
        var log = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().OrderByDescending(a => a.OccurredAt).FirstAsync(a => a.Operation == "CreateReservationCommand" && a.ActorUserId == Waterman.UserId));
        Assert.Equal(farmer.HouseholdId, log.OnBehalfOfHouseholdId); // işlemi yapan ve adına yapılan hane ayrı

        await F.WithDb((db, _) => db.Households.Where(h => h.Id == other.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.Status, HouseholdStatus.Inactive)));
        Assert.Equal(HttpStatusCode.Conflict, (await Req(other, well, At(3, "10:00"), At(3, "12:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Req(Waterman, well, At(3, "10:00"), At(3, "12:00"), other.HouseholdId)).StatusCode);
    }
}

public sealed class ReservationApprovalTests : Faz8TestBase
{
    [DbFact]
    public async Task Approval_can_change_the_time_keeps_the_original_request_and_notifies_by_the_household_channel()
    {
        var farmer = await Farmer();
        await SetChannel(farmer, NotificationChannel.Sms);
        var well = await NewWell();
        var id = await Pending(farmer, well, At(2, "10:00"), At(2, "12:00"));
        F.Sms.Clear();
        var approved = await Ok(await Act(Waterman, id, "approve", new { startAt = At(2, "14:00"), endAt = At(2, "16:00"), note = "öğleden sonra" }));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal(At(2, "10:00"), approved.GetProperty("requestedStartAt").GetDateTimeOffset());
        Assert.Equal(At(2, "14:00"), approved.GetProperty("startAt").GetDateTimeOffset());
        Assert.False(approved.GetProperty("selfApproved").GetBoolean());
        await F.RunJobs();
        var name = approved.GetProperty("resourceName").GetString()!;
        var sms = Assert.Single(F.Sms.Messages, m => m.PhoneE164.EndsWith(farmer.Phone[^10..]));
        var date = TurkeyTime.ToLocalDate(At(2, "14:00")).ToString("dd.MM.yyyy");
        Assert.Contains(name, sms.Text);
        Assert.Contains($"{date} 14:00-16:00", sms.Text);
        Assert.Contains($"{date} 10:00-12:00", sms.Text); // eski saat de yazılır
        Assert.Empty(await NotesOf(farmer.UserId, "reservation.approved")); // SMS tercihli: uygulama içi yok

        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, id, "approve")));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, id, "reject", new { reason = "geç kaldı" })));

        // uygulama tercihli hane: uygulama içi bildirim; tarih ve kaynak yazar
        var app = await Farmer();
        var id2 = await Pending(app, well, At(3, "10:00"), At(3, "12:00"));
        await Ok(await Act(Waterman, id2, "approve"));
        var note = Assert.Single(await NotesOf(app.UserId, "reservation.approved"));
        Assert.Contains(name, note.Body);
        Assert.Contains("10:00-12:00", note.Body);
    }

    [DbFact]
    public async Task Approval_with_a_changed_time_rechecks_conflicts_and_limits_and_flags_an_override()
    {
        var a = await Farmer(); var b = await Farmer();
        var well = await NewWell();
        await ApprovedWell(b, well, At(2, "14:00"), At(2, "16:00"));
        var id = await Pending(a, well, At(2, "10:00"), At(2, "12:00"));
        Assert.Equal("reservation_conflict", await ErrorCode(await Act(Waterman, id, "approve", new { startAt = At(2, "15:00"), endAt = At(2, "17:00") })));
        var tooLong = await Body(await Act(Waterman, id, "approve", new { startAt = At(2, "08:00"), endAt = At(2, "13:00") }));
        Assert.Equal(("reservation_max_duration", true), (tooLong.GetProperty("code").GetString(), tooLong.GetProperty("canOverride").GetBoolean()));
        Assert.Equal("reservation_conflict", await ErrorCode(await Act(Waterman, id, "approve", new { startAt = At(2, "10:00"), endAt = At(2, "15:00"), overrideReason = "uzun sulama gerekli" }))); // 14-15 dolu
        var forced = await Ok(await Act(Waterman, id, "approve", new { startAt = At(2, "08:00"), endAt = At(2, "14:00"), overrideReason = "uzun sulama gerekli" }));
        Assert.True(forced.GetProperty("exceededLimit").GetBoolean());
        Assert.Equal("Approved", forced.GetProperty("status").GetString());

        var c = await Farmer();
        var id3 = await Pending(c, well, At(4, "10:00"), At(4, "12:00"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, id3, "approve", new { startAt = At(4, "10:10"), endAt = At(4, "12:00") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, id3, "approve", new { startAt = At(4, "11:00") })).StatusCode);
        // aynı türdeki başka kuyuya kaydırarak onay; makineye kaydırılamaz
        var other = await NewWell();
        var moved = await Ok(await Act(Waterman, id3, "approve", new { resourceId = other }));
        Assert.Equal(other, moved.GetProperty("resourceId").GetGuid());
        var id4 = await Pending(await Farmer(), well, At(6, "10:00"), At(6, "12:00"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, id4, "approve", new { resourceId = await NewMachine() })).StatusCode);
    }

    [DbFact]
    public async Task Approving_ones_own_request_or_own_household_is_flagged_and_filterable()
    {
        var ws = await F.CreateUser(["waterman"], withHousehold: true);
        var well = await NewWell();
        var own = await Pending(ws, well, At(2, "10:00"), At(2, "12:00"));
        var alien = await Pending(await Farmer(), well, At(3, "10:00"), At(3, "12:00"));
        Assert.True((await Ok(await Act(ws, own, "approve"))).GetProperty("selfApproved").GetBoolean());
        Assert.False((await Ok(await Act(ws, alien, "approve"))).GetProperty("selfApproved").GetBoolean());

        var self = await Ok(await As(Waterman).GetAsync("/api/reservations/requests?selfApprovedOnly=true"));
        Assert.Equal(own, Assert.Single(self.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "ApproveReservationCommand" && a.ActorUserId == ws.UserId && a.OnBehalfOfHouseholdId == ws.HouseholdId && a.IsSelfApproval)));
    }

    [DbFact]
    public async Task Rejection_needs_a_reason_shows_it_in_app_only_and_frees_the_slot()
    {
        var app = await Farmer();
        var sms = await Farmer();
        await SetChannel(sms, NotificationChannel.Sms);
        var well = await NewWell();
        var id1 = await Pending(app, well, At(1, "10:00"), At(1, "12:00"));
        var id2 = await Pending(sms, well, At(2, "10:00"), At(2, "12:00"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, id1, "reject", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(app, id1, "reject", new { reason = "olmaz bu" })).StatusCode);
        var rejected = await Ok(await Act(Waterman, id1, "reject", new { reason = "Kuyu bakımda GIZLIGEREKCE" }));
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Contains("GIZLIGEREKCE", Assert.Single(await NotesOf(app.UserId, "reservation.rejected")).Body);
        F.Sms.Clear();
        await Ok(await Act(Waterman, id2, "reject", new { reason = "Başka gerekçe GIZLIGEREKCE" }));
        await F.RunJobs();
        var message = Assert.Single(F.Sms.Messages, m => m.PhoneE164.EndsWith(sms.Phone[^10..]));
        Assert.DoesNotContain("GIZLIGEREKCE", message.Text);
        Assert.Empty(await NotesOf(sms.UserId, "reservation.rejected"));
        await Ok(await Req(await Farmer(), well, At(1, "10:00"), At(1, "12:00")));
    }

    [DbFact]
    public async Task Farmer_cancellation_follows_the_window_and_staff_cancel_with_a_reason_and_notify()
    {
        var farmer = await Farmer(); var stranger = await Farmer(); var lateFarmer = await Farmer();
        var well = await NewWell();
        var pending = await Pending(farmer, well, At(3, "10:00"), At(3, "12:00"));
        Assert.Equal(HttpStatusCode.NotFound, (await Act(stranger, pending, "cancel")).StatusCode); // başkasınınki "yok"
        Assert.Equal("Cancelled", (await Ok(await Act(farmer, pending, "cancel"))).GetProperty("status").GetString()); // beklemedeki: gerekçesiz
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(farmer, pending, "cancel")));

        var early = await ApprovedWell(farmer, well, At(1, "10:00"), At(1, "12:00")); // başlangıca ~28 saat
        Assert.Equal("Cancelled", (await Ok(await Act(farmer, early, "cancel"))).GetProperty("status").GetString());

        var late = await ApprovedWell(lateFarmer, well, At(1, "10:00"), At(1, "12:00"));
        AdvanceTo(At(1, "00:00")); // başlangıca 10 saat kaldı (12 saatten az)
        Assert.Equal("reservation_cancel_window", await ErrorCode(await Act(lateFarmer, late, "cancel")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, late, "cancel")).StatusCode); // çalışan gerekçe yazmalı
        var cancelled = await Ok(await Act(Waterman, late, "cancel", new { reason = "Pompa arızası GIZLIGEREKCE" }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Contains("GIZLIGEREKCE", Assert.Single(await NotesOf(lateFarmer.UserId, "reservation.cancelled")).Body);
    }

    [DbFact]
    public async Task Cancel_window_is_a_setting_and_nothing_can_be_cancelled_after_completion()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        await Ok(await As(Board).PutAsJsonAsync("/api/reservations/settings", new { waterMaxHours = 4m, waterMinGapHours = 240, horizonDays = 30, farmerCancelHoursBefore = 48 }));
        var id = await ApprovedWell(farmer, well, At(1, "10:00"), At(1, "12:00")); // ~28 saat < 48
        Assert.Equal("reservation_cancel_window", await ErrorCode(await Act(farmer, id, "cancel")));
        AdvanceTo(At(1, "15:00"));
        await Ok(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m }));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, id, "cancel", new { reason = "yanlış" })));
    }

    [DbFact]
    public async Task Machine_approval_requires_a_valid_free_operator_and_the_operator_is_notified_and_changeable()
    {
        var f1 = await Farmer(); var f2 = await Farmer(); var f3 = await Farmer();
        var m1 = await NewMachine(); var m2 = await NewMachine();
        var id = await Pending(f1, m1, At(2, "10:00"), At(2, "14:00"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Waterman, id, "approve", new { operatorUserId = Operator.UserId })).StatusCode); // sucu makineyi onaylayamaz
        Assert.Equal("operator_required", await ErrorCode(await Act(Operator, id, "approve")));
        Assert.Equal("operator_required", await ErrorCode(await Act(Operator, id, "approve", new { operatorUserId = f2.UserId }))); // izni olmayan
        Assert.Equal("operator_required", await ErrorCode(await Act(Operator, id, "approve", new { operatorUserId = Guid.NewGuid() })));

        var ops = await Ok(await As(Operator).GetAsync($"/api/reservations/machine-operators?startAt={Q(At(2, "10:00"))}&endAt={Q(At(2, "14:00"))}"));
        Assert.Contains(ops.EnumerateArray(), o => o.GetProperty("userId").GetGuid() == Operator2.UserId);
        Assert.DoesNotContain(ops.EnumerateArray(), o => o.GetProperty("userId").GetGuid() == f2.UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(f2).GetAsync("/api/reservations/machine-operators")).StatusCode);

        var approved = await Ok(await Act(Operator, id, "approve", new { operatorUserId = Operator2.UserId }));
        Assert.Equal(Operator2.UserId, approved.GetProperty("operatorUserId").GetGuid());
        Assert.Single(await NotesOf(Operator2.UserId, "reservation.operator_assigned"));

        // aynı operatör aynı saatte başka makinede: çakışma
        var other = await Pending(f2, m2, At(2, "12:00"), At(2, "15:00"));
        Assert.Equal("operator_conflict", await ErrorCode(await Act(Operator, other, "approve", new { operatorUserId = Operator2.UserId })));
        var ok = await Ok(await Act(Operator, other, "approve", new { operatorUserId = Operator.UserId }));
        Assert.Equal(Operator.UserId, ok.GetProperty("operatorUserId").GetGuid());

        // operatör değiştirme: dolu operatöre 409, boşa geçer; eski operatöre kaldırıldı bildirimi
        Assert.Equal("operator_conflict", await ErrorCode(await Act(Operator, id, "operator", new { operatorUserId = Operator.UserId })));
        var third = await F.CreateUser(["machine-operator"]);
        var changed = await Ok(await Act(Operator, id, "operator", new { operatorUserId = third.UserId }));
        Assert.Equal(third.UserId, changed.GetProperty("operatorUserId").GetGuid());
        Assert.Single(await NotesOf(Operator2.UserId, "reservation.operator_released"));
        Assert.Single(await NotesOf(third.UserId, "reservation.operator_assigned"));
        // beklemedeki işte operatör değiştirilemez
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Operator, await Pending(f3, m1, At(5, "10:00"), At(5, "12:00")), "operator", new { operatorUserId = third.UserId })));
        // kuyuya operatör verilemez
        var wellId = await Pending(f3, await NewWell(), At(6, "10:00"), At(6, "12:00"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, wellId, "approve", new { operatorUserId = third.UserId })).StatusCode);
    }

    [DbFact]
    public async Task Operator_double_booking_is_blocked_by_the_database_even_when_approvals_race()
    {
        var m1 = await NewMachine(); var m2 = await NewMachine();
        var id1 = await Pending(await Farmer(), m1, At(2, "10:00"), At(2, "13:00"));
        var id2 = await Pending(await Farmer(), m2, At(2, "11:00"), At(2, "14:00"));
        var results = await Task.WhenAll(new[] { id1, id2 }.Select(id => Act(Operator, id, "approve", new { operatorUserId = Operator2.UserId })));
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        Assert.Equal("operator_conflict", await ErrorCode(results.Single(r => !r.IsSuccessStatusCode)));
        Assert.Equal(1, await F.WithDb((db, _) => db.Reservations.CountAsync(r => r.OperatorUserId == Operator2.UserId && r.Status == ReservationStatus.Approved)));
    }

    [DbFact]
    public async Task Pending_requests_expire_at_their_start_even_before_the_worker_runs_and_never_block_the_slot()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var well = await NewWell();
        var stale = await Pending(f1, well, At(1, "10:00"), At(1, "14:00"));
        AdvanceTo(At(1, "11:00")); // başlama saati geçti; işçi henüz çalışmadı
        Assert.Equal("reservation_expired", await ErrorCode(await Act(Waterman, stale, "approve")));
        Assert.Equal("reservation_expired", await ErrorCode(await Act(Waterman, stale, "reject", new { reason = "çok geç" })));
        var avail = await Ok(await As(f2).GetAsync($"/api/reservations/availability?resourceId={well}&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}"));
        Assert.Empty(avail.GetProperty("busyRanges").EnumerateArray()); // süresi geçmiş bekleyen dolu sayılmaz

        // aynı saatin kalanı yeni talebe açık (işçi çalışmadan da); eski talep düşer ve çiftçisine bildirim gider
        await Ok(await Req(f2, well, At(1, "11:30"), At(1, "14:00")));
        Assert.Equal(ReservationStatus.Expired, (await Res(stale)).Status);
        Assert.Single(await NotesOf(f1.UserId, "reservation.expired"));
        Assert.Equal(0, await RunExpiry());
        Assert.Single(await NotesOf(f1.UserId, "reservation.expired")); // çift bildirim yok
    }

    [DbFact]
    public async Task Expiry_worker_expires_due_requests_notifies_audits_and_is_idempotent()
    {
        var app = await Farmer(); var sms = await Farmer();
        await SetChannel(sms, NotificationChannel.Sms);
        var well = await NewWell(); var well2 = await NewWell();
        var a = await Pending(app, well, At(1, "10:00"), At(1, "12:00"));
        var b = await Pending(sms, well2, At(1, "10:00"), At(1, "12:00"));
        var future = await Pending(app, well2, At(3, "10:00"), At(3, "12:00"));
        var approved = await ApprovedWell(await Farmer(), well, At(1, "14:00"), At(1, "15:00"));
        AdvanceTo(At(1, "10:30"));
        F.Sms.Clear();
        Assert.Equal(2, await RunExpiry());
        Assert.Equal(0, await RunExpiry());
        Assert.Equal((ReservationStatus.Expired, ReservationStatus.Expired, ReservationStatus.Pending, ReservationStatus.Approved),
            ((await Res(a)).Status, (await Res(b)).Status, (await Res(future)).Status, (await Res(approved)).Status));
        Assert.NotNull((await Res(a)).ExpiredAt);
        Assert.Single(await NotesOf(app.UserId, "reservation.expired"));
        await F.RunJobs();
        Assert.Single(F.Sms.Messages, m => m.PhoneE164.EndsWith(sms.Phone[^10..]));
        Assert.Empty(await NotesOf(sms.UserId, "reservation.expired")); // SMS tercihli
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(l => l.Operation == "RezervasyonSureDolumu" && l.OnBehalfOfHouseholdId == app.HouseholdId)));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, a, "approve")));
    }

    [DbFact]
    public async Task Availability_shows_only_busy_ranges_without_who_and_staff_calendar_shows_the_household()
    {
        var a = await Farmer(); var b = await Farmer();
        var well = await NewWell();
        var pendingId = await Pending(a, well, At(1, "10:00"), At(1, "12:00"));
        await ApprovedWell(b, well, At(1, "14:00"), At(1, "16:00"));
        string Url(Guid r) => $"/api/reservations/availability?resourceId={r}&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}";

        var asB = await Ok(await As(b).GetAsync(Url(well)));
        var ranges = asB.GetProperty("busyRanges").EnumerateArray().ToList();
        Assert.Equal(2, ranges.Count);
        Assert.All(ranges, r => Assert.Equal(new[] { "endAt", "isMine", "startAt" }, r.EnumerateObject().Select(p => p.Name).OrderBy(x => x))); // hane/kişi/durum/kimlik yok
        Assert.Equal(new[] { false, true }, ranges.Select(r => r.GetProperty("isMine").GetBoolean()).OrderBy(x => x));
        Assert.DoesNotContain(a.HouseholdId!.Value.ToString(), asB.GetRawText());

        var calendar = await Ok(await As(Waterman).GetAsync($"/api/reservations/calendar?kind=Well&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}"));
        Assert.Contains(calendar.EnumerateArray(), x => x.GetProperty("householdId").GetGuid() == a.HouseholdId);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(a).GetAsync($"/api/reservations/calendar?from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(a).GetAsync("/api/reservations/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(b).GetAsync($"/api/reservations/requests/{pendingId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Operator).GetAsync(Url(well))).StatusCode); // makine personeli kuyu müsaitliğine izinli değil

        var mineB = await Ok(await As(b).GetAsync("/api/reservations/requests/mine"));
        Assert.Equal(1, mineB.GetProperty("totalCount").GetInt32());
    }
}

public sealed class ReservationUsageTests : Faz8TestBase
{
    [DbFact]
    public async Task Completion_writes_the_charge_to_the_ledger_in_the_same_transaction_with_a_price_snapshot()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var well = await NewWell();
        var id = await ApprovedWell(farmer, well, At(1, "10:00"), At(1, "14:00"));

        Assert.Equal("reservation_not_started", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 1m })));
        AdvanceTo(At(1, "13:00"));
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:30"), actualHours = 3m }))); // bitiş 13:30 gelecekte
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:10"), actualHours = 1m })));
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 1.25m })));
        AdvanceTo(At(1, "15:00"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(farmer, id, "complete", new { actualStartAt = At(1, "10:30"), actualHours = 3m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Operator, id, "complete", new { actualStartAt = At(1, "10:30"), actualHours = 3m })).StatusCode); // makine personeli kuyuyu giremez

        var done = await Ok(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:30"), actualHours = 3m }));
        Assert.Equal("Completed", done.GetProperty("status").GetString());
        Assert.Equal((3m, 100m, 300m), (Dec(done, "actualHours"), Dec(done, "unitPrice"), Dec(done, "chargeAmount")));
        var entry = Assert.Single(await LedgerOf(id));
        Assert.Equal((LedgerSources.Water, LedgerCategory.ModuleCharge, LedgerUnit.Hour), (entry.SourceModule, entry.Category, entry.Unit));
        Assert.Equal((3m, 100m, hh), (entry.Quantity, entry.UnitPrice, entry.HouseholdId));
        Assert.Equal(At(1, "10:30"), entry.OccurredAt);
        Assert.Equal(-300m, await Balance(hh));

        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:30"), actualHours = 3m })));
        // genel ters kayıt yolu su/makine kayıtlarına kapalı
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{entry.Id}/reverse", new { reason = "deneme" })).StatusCode);
        Assert.Single(await LedgerOf(id));
    }

    [DbFact]
    public async Task Real_usage_longer_than_the_reservation_may_overlap_another_reservation()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var well = await NewWell();
        var first = await ApprovedWell(f1, well, At(1, "10:00"), At(1, "12:00"));
        var second = await ApprovedWell(f2, well, At(1, "12:00"), At(1, "14:00"));
        AdvanceTo(At(1, "20:00"));
        var done = await Ok(await Act(Waterman, first, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 5m })); // 15:00'e kadar: ikincisiyle çakışır
        Assert.Equal(5m, Dec(done, "actualHours"));
        await Ok(await Act(Waterman, second, "complete", new { actualStartAt = At(1, "12:00"), actualHours = 2m }));
        Assert.Equal(-500m, await Balance(f1.HouseholdId!.Value));
        Assert.Equal(-200m, await Balance(f2.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Unpriced_resource_can_be_requested_but_not_approved_until_a_price_covers_the_day()
    {
        var machine = await NewMachine();
        var code = await PriceCodeOf(machine);
        await SetPrice(code, null);
        var id = await Pending(await Farmer(), machine, At(1, "10:00"), At(1, "12:00"));
        Assert.Equal("price_not_defined", await ErrorCode(await Act(Operator, id, "approve", new { operatorUserId = Operator2.UserId })));
        await AddPriceFrom(code, D0.AddDays(2), 80m); // ücret rezervasyondan SONRAKİ günden geçerli: yine onaylanamaz
        Assert.Equal("price_not_defined", await ErrorCode(await Act(Operator, id, "approve", new { operatorUserId = Operator2.UserId })));
        Assert.Equal(ReservationStatus.Pending, (await Res(id)).Status);
        await SetPrice(code, 80m);
        await Ok(await Act(Operator, id, "approve", new { operatorUserId = Operator2.UserId }));
    }

    [DbFact]
    public async Task Usage_due_list_has_started_approved_jobs_oldest_first()
    {
        var well = await NewWell();
        var oldest = await ApprovedWell(await Farmer(), well, At(0, "08:00"), At(0, "10:00"));
        var newer = await ApprovedWell(await Farmer(), well, At(1, "08:00"), At(1, "10:00"));
        await ApprovedWell(await Farmer(), well, At(3, "08:00"), At(3, "10:00")); // henüz başlamadı
        await Pending(await Farmer(), well, At(4, "08:00"), At(4, "10:00"));
        AdvanceTo(At(1, "12:00"));
        async Task<List<Guid>> Due() => (await Ok(await As(Waterman).GetAsync($"/api/reservations/requests?usageDueOnly=true&resourceId={well}")))
            .GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([oldest, newer], await Due());
        await Ok(await Act(Waterman, oldest, "complete", new { actualStartAt = At(0, "08:00"), actualHours = 2m }));
        Assert.Equal([newer], await Due());
    }

    [DbFact]
    public async Task Price_is_the_one_valid_on_the_usage_day_and_missing_or_zero_prices_are_handled()
    {
        var f1 = await Farmer(); var f2 = await Farmer(); var f0 = await Farmer();
        var machine = await NewMachine();
        var code = await PriceCodeOf(machine);
        var noPrice = await ApprovedMachine(f0, machine, At(1, "10:00"), At(1, "12:00"));
        await SetPrice(code, null);
        AdvanceTo(At(1, "13:00"));
        Assert.Equal("price_not_defined", await ErrorCode(await Act(Operator, noPrice, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m }))); // fiyat yok
        Assert.Equal(ReservationStatus.Approved, (await Res(noPrice)).Status);
        await SetPrice(code, 50m);
        await AddPriceFrom(code, D0.AddDays(2), 80m);

        var early = await ApprovedMachine(f1, machine, At(2, "00:00"), At(2, "02:00"));
        var late = await ApprovedMachine(f2, machine, At(2, "10:00"), At(2, "12:00"));
        AdvanceTo(At(2, "14:00"));
        // rezervasyon 2. gün 00:00 ama gerçek kullanım önceki gün 23:30'da başladı: kullanım günü 1. gün -> 50
        var r1 = await Ok(await Act(Operator, early, "complete", new { actualStartAt = At(1, "23:30"), actualHours = 1m }));
        Assert.Equal((50m, 50m), (Dec(r1, "unitPrice"), Dec(r1, "chargeAmount")));
        var r2 = await Ok(await Act(Operator, late, "complete", new { actualStartAt = At(2, "10:00"), actualHours = 2m }));
        Assert.Equal((80m, 160m), (Dec(r2, "unitPrice"), Dec(r2, "chargeAmount")));
        var e = Assert.Single(await LedgerOf(late));
        Assert.Equal((LedgerSources.Machine, 80m, 160m), (e.SourceModule, e.UnitPrice, e.Amount));

        // fiyatı olmayan kuyu: 409 ve hiçbir şey yazılmaz
        var farmer = await Farmer();
        var well = await NewWell();
        var id = await ApprovedWell(farmer, well, At(3, "10:00"), At(3, "12:00"));
        await SetPrice("water", null);
        AdvanceTo(At(3, "14:00"));
        Assert.Equal("price_not_defined", await ErrorCode(await Act(Waterman, id, "complete", new { actualStartAt = At(3, "10:00"), actualHours = 2m })));
        Assert.Equal(ReservationStatus.Approved, (await Res(id)).Status);
        Assert.Empty(await LedgerOf(id));
        // 0 TL ücret: kullanım kaydedilir, cari kayıt yazılmaz
        await SetPrice("water", 0m);
        var free = await Ok(await Act(Waterman, id, "complete", new { actualStartAt = At(3, "10:00"), actualHours = 2m }));
        Assert.Equal(0m, Dec(free, "chargeAmount"));
        Assert.Empty(await LedgerOf(id));
    }

    [DbFact]
    public async Task Machine_usage_is_entered_by_the_machine_approver_only()
    {
        var farmer = await Farmer();
        var machine = await NewMachine();
        await SetPrice(await PriceCodeOf(machine), 60m);
        var id = await ApprovedMachine(farmer, machine, At(1, "10:00"), At(1, "12:00"));
        AdvanceTo(At(1, "13:00"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Waterman, id, "mark-unused", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Waterman, id, "reject", new { reason = "yetkisiz" })).StatusCode);
        var done = await Ok(await Act(Operator, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m }));
        Assert.Equal(120m, Dec(done, "chargeAmount"));
        Assert.Equal(-120m, await Balance(farmer.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Double_completion_in_parallel_writes_one_charge()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var id = await ApprovedWell(farmer, well, At(1, "10:00"), At(1, "12:00"));
        AdvanceTo(At(1, "13:00"));
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m })));
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        Assert.All(results.Where(r => !r.IsSuccessStatusCode), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single(await LedgerOf(id));
        Assert.Equal(-200m, await Balance(farmer.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Not_used_is_only_possible_after_the_start_writes_no_charge_and_reverts_a_completed_usage_with_a_reversal()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var well = await NewWell();
        var unused = await ApprovedWell(f1, well, At(1, "10:00"), At(1, "12:00"));
        var used = await ApprovedWell(f2, well, At(1, "13:00"), At(1, "15:00"));
        Assert.Equal("reservation_not_started", await ErrorCode(await Act(Waterman, unused, "mark-unused", new { })));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, await Pending(await Farmer(), well, At(4, "10:00"), At(4, "12:00")), "mark-unused", new { })));
        AdvanceTo(At(1, "16:00"));
        var marked = await Ok(await Act(Waterman, unused, "mark-unused", new { reason = "gelmedi" }));
        Assert.Equal("NotUsed", marked.GetProperty("status").GetString());
        Assert.Empty(await LedgerOf(unused));
        Assert.Equal(0m, await Balance(f1.HouseholdId!.Value));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, unused, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 1m })));
        Assert.Equal("reservation_invalid_state", await ErrorCode(await Act(Waterman, unused, "mark-unused", new { })));

        await Ok(await Act(Waterman, used, "complete", new { actualStartAt = At(1, "13:00"), actualHours = 2m }));
        Assert.Equal(-200m, await Balance(f2.HouseholdId!.Value));
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, used, "mark-unused", new { })).StatusCode); // geri almada gerekçe zorunlu
        var reverted = await Ok(await Act(Waterman, used, "mark-unused", new { reason = "Yanlış kayıt, çiftçi sulamadı" }));
        Assert.Equal("NotUsed", reverted.GetProperty("status").GetString());
        Assert.Equal(0m, await Balance(f2.HouseholdId!.Value));
        var entries = await LedgerOf(used);
        Assert.Equal(2, entries.Count);
        Assert.Equal(entries[0].Id, entries[1].ReversesEntryId);
    }

    [DbFact]
    public async Task Correction_reverses_the_old_charge_adds_a_new_revision_and_keeps_the_history()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var well = await NewWell();
        var id = await ApprovedWell(farmer, well, At(1, "10:00"), At(1, "12:00"));
        AdvanceTo(At(1, "20:00"));
        await Ok(await Act(Waterman, id, "complete", new { actualStartAt = At(1, "10:00"), actualHours = 2m }));
        Assert.Equal(-200m, await Balance(hh));

        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Waterman, id, "correct", new { actualStartAt = At(1, "10:00"), actualHours = 3m, reason = "" })).StatusCode);
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, id, "correct", new { actualStartAt = At(1, "19:00"), actualHours = 3m, reason = "bitiş gelecekte" })));
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(farmer, id, "correct", new { actualStartAt = At(1, "10:00"), actualHours = 3m, reason = "çiftçi" })).StatusCode);

        var fixedIt = await Ok(await Act(Waterman, id, "correct", new { actualStartAt = At(1, "10:30"), actualHours = 3.5m, reason = "Pompa sayacı 3,5 saat gösterdi" }));
        Assert.Equal((3.5m, 350m, 1), (Dec(fixedIt, "actualHours"), Dec(fixedIt, "chargeAmount"), fixedIt.GetProperty("correctionCount").GetInt32()));
        Assert.Equal(-350m, await Balance(hh));
        var entries = await LedgerOf(id);
        Assert.Equal(3, entries.Count); // orijinal, ters kayıt, yeni revizyon
        Assert.Equal(entries[0].Id, entries[1].ReversesEntryId);
        Assert.Equal((350m, 3.5m, 100m), (entries[2].Amount, entries[2].Quantity, entries[2].UnitPrice));
        Assert.Equal(At(1, "10:30"), entries[2].OccurredAt);
        Assert.Equal(1, await F.WithDb((db, _) => db.ReservationCorrections.CountAsync(c => c.ReservationId == id)));

        // eşzamanlı aynı düzeltme: hepsi geçerli ama sıralı uygulanır; bakiye son değere eşit olmalı ve her düzeltme tam bir ters + yeni kayıt üretir
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Act(Waterman, id, "correct", new { actualStartAt = At(1, "10:00"), actualHours = 4m + (i * 0.5m) % 2m, reason = "paralel" })));
        var ok = results.Count(r => r.IsSuccessStatusCode);
        Assert.True(ok >= 1);
        Assert.Equal(3 + ok * 2, (await LedgerOf(id)).Count);
        var final = (await Res(id)).ChargeAmount;
        Assert.Equal(-final, await Balance(hh));
    }

    [DbFact]
    public async Task Late_usage_in_a_closed_period_is_written_to_the_open_period_with_the_real_date_and_the_usage_day_price_and_corrections_follow()
    {
        var fa = await Farmer(); var fb = await Farmer(); var fc = await Farmer();
        var well = await NewWell();
        // Hepsi D0 gününde (dönem sınırında testin kırılmaması için): saat D0 06:00'da
        var a = await ApprovedWell(fa, well, At(0, "07:00"), At(0, "09:00"));
        var c = await ApprovedWell(fc, well, At(0, "10:00"), At(0, "12:00"));
        var b = await ApprovedWell(fb, well, At(0, "13:00"), At(0, "15:00"));
        await AddPriceFrom("water", D0.AddDays(1), 150m); // sonraki günlerin fiyatı farklı: geç girilen kullanım yine D0 fiyatını (100) taşımalı
        AdvanceTo(At(0, "16:00"));
        await Ok(await Act(Waterman, a, "complete", new { actualStartAt = At(0, "07:00"), actualHours = 2m }));
        await Ok(await Act(Waterman, c, "complete", new { actualStartAt = At(0, "10:00"), actualHours = 2m }));
        Assert.Equal(-200m, await Balance(fa.HouseholdId!.Value));

        var period = (await Periods()).Single(p => p.StartDate <= D0 && D0 <= p.EndDate);
        AdvancePast(period);
        await Prepare(period.Id);
        await Ok(await Approve(period.Id, 1)); // dönem kapandı
        var openPeriod = (await Periods()).Single(p => p.Status == PeriodStatus.Open && p.StartDate <= Today && Today <= p.EndDate);

        // (1) Kapalı döneme düşen kullanım artık 409 değil: borç açık döneme yazılır
        var late = await Ok(await Act(Waterman, b, "complete", new { actualStartAt = At(0, "13:00"), actualHours = 2m }));
        Assert.True(late.GetProperty("lateEntered").GetBoolean());
        Assert.Equal(At(0, "13:00"), late.GetProperty("actualStartAt").GetDateTimeOffset()); // gerçek tarih korunur
        Assert.Equal((100m, 200m), (Dec(late, "unitPrice"), Dec(late, "chargeAmount"))); // o günün fiyatı, bugünün (150) değil
        var entry = Assert.Single(await LedgerOf(b));
        Assert.Equal(openPeriod.Id, entry.PeriodId);
        Assert.NotEqual(period.Id, entry.PeriodId);
        Assert.Contains("geç girilen kullanım", entry.Description);
        Assert.Contains(TurkeyTime.ToLocalDate(At(0, "13:00")).ToString("dd.MM.yyyy"), entry.Description);
        Assert.Equal(-200m, await Balance(fb.HouseholdId!.Value));
        Assert.False((await Ok(await As(Waterman).GetAsync($"/api/reservations/requests/{a}"))).GetProperty("reservation").GetProperty("lateEntered").GetBoolean());

        // (2) Düzeltme: orijinal kapalı dönemde -> ters kayıt güncel döneme; yeni kayıt (kullanım günü kapalı) açık döneme; çift borç yok
        var fixedIt = await Ok(await Act(Waterman, a, "correct", new { actualStartAt = At(0, "07:00"), actualHours = 3m, reason = "Sayaç 3 saat gösterdi" }));
        Assert.True(fixedIt.GetProperty("lateEntered").GetBoolean());
        Assert.Equal((3m, 300m), (Dec(fixedIt, "actualHours"), Dec(fixedIt, "chargeAmount")));
        var entries = await LedgerOf(a);
        Assert.Equal(3, entries.Count);
        Assert.Equal(period.Id, entries[0].PeriodId); // kilitli dönemdeki orijinal değişmedi
        Assert.Equal(entries[0].Id, entries[1].ReversesEntryId);
        Assert.Equal((openPeriod.Id, openPeriod.Id), (entries[1].PeriodId, entries[2].PeriodId));
        Assert.Equal(300m, entries[2].Amount);
        Assert.Equal(-300m, await Balance(fa.HouseholdId!.Value)); // -200 devir, +200 ters, -300 yeni

        // (3) Kullanılmadı'ya geri alma kapalı dönemi bozmaz: ters kayıt güncel döneme
        var reverted = await Ok(await Act(Waterman, c, "mark-unused", new { reason = "kapanan dönemden sonra fark edildi" }));
        Assert.Equal("NotUsed", reverted.GetProperty("status").GetString());
        var cEntries = await LedgerOf(c);
        Assert.Equal(2, cEntries.Count);
        Assert.Equal(openPeriod.Id, cEntries[1].PeriodId);
        Assert.Equal(0m, await Balance(fc.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Settlement_draft_warns_about_ended_approved_reservations_without_usage_and_does_not_block_approval()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var machine = await NewMachine();
        await SetPrice(await PriceCodeOf(machine), 60m);
        var unentered = await ApprovedWell(farmer, well, At(0, "07:00"), At(0, "09:00"));
        var machineJob = await ApprovedMachine(await Farmer(), machine, At(0, "10:00"), At(0, "12:00"));
        var entered = await ApprovedWell(await Farmer(), well, At(0, "13:00"), At(0, "14:00"));
        var future = await ApprovedWell(await Farmer(), well, At(0, "20:00"), At(0, "22:00")); // henüz bitmedi: uyarıda yok
        var cancelled = await ApprovedWell(await Farmer(), well, At(0, "15:00"), At(0, "16:00"));
        await Ok(await Act(Waterman, cancelled, "cancel", new { reason = "iptal edildi" }));
        AdvanceTo(At(0, "16:30"));
        await Ok(await Act(Waterman, entered, "complete", new { actualStartAt = At(0, "13:00"), actualHours = 1m }));
        await Charge(farmer.HouseholdId!.Value, 1, 1, F.Clock.GetUtcNow()); // dönemi oluştur
        var period = (await Periods()).Single(p => p.StartDate <= D0 && D0 <= p.EndDate);

        var prepared = await Prepare(period.Id);
        var warn = prepared.GetProperty("unenteredUsage");
        var ids = warn.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("reservationId").GetGuid()).ToHashSet();
        Assert.Contains(unentered, ids);
        Assert.Contains(machineJob, ids);
        Assert.DoesNotContain(entered, ids);
        Assert.DoesNotContain(future, ids);
        Assert.DoesNotContain(cancelled, ids);
        var w = warn.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("reservationId").GetGuid() == unentered);
        Assert.Equal(farmer.HouseholdId, w.GetProperty("householdId").GetGuid());
        Assert.False(string.IsNullOrEmpty(w.GetProperty("memberNo").GetString()));
        Assert.False(string.IsNullOrEmpty(w.GetProperty("resourceName").GetString()));
        Assert.Equal(At(0, "07:00"), w.GetProperty("startAt").GetDateTimeOffset());
        Assert.Equal(ids.Count, warn.GetProperty("count").GetInt32());

        // hakediş görüntüleme (Ledger.View) da görür; onay engellenmez
        var viewed = await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{period.Id}/settlement"));
        Assert.Equal(ids.Count, viewed.GetProperty("run").GetProperty("unenteredUsage").GetProperty("count").GetInt32());
        AdvancePast(period);
        await Ok(await Approve(period.Id, 1));
        // kapanan dönemde uyarı artık yoktur; geç girilen kullanım yine de girilebilir
        Assert.Equal(0, (await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{period.Id}/settlement"))).GetProperty("run").GetProperty("unenteredUsage").GetProperty("count").GetInt32());
        var late = await Ok(await Act(Waterman, unentered, "complete", new { actualStartAt = At(0, "07:00"), actualHours = 2m }));
        Assert.True(late.GetProperty("lateEntered").GetBoolean());
    }

    [DbFact]
    public async Task Actual_start_cannot_be_more_than_24_hours_after_the_reservation_end()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var well = await NewWell();
        var a = await ApprovedWell(f1, well, At(0, "07:00"), At(0, "09:00"));
        var b = await ApprovedWell(f2, well, At(0, "10:00"), At(0, "12:00"));
        AdvanceTo(At(4, "00:00"));
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, a, "complete", new { actualStartAt = At(1, "09:30"), actualHours = 1m }))); // bitişten 24,5 saat sonra
        Assert.Equal(HttpStatusCode.OK, (await Act(Waterman, a, "complete", new { actualStartAt = At(1, "09:00"), actualHours = 1m })).StatusCode); // tam 24 saat: serbest
        Assert.Equal("reservation_invalid_usage", await ErrorCode(await Act(Waterman, a, "correct", new { actualStartAt = At(2, "10:00"), actualHours = 1m, reason = "çok geç bir gün" })));
        await Ok(await Act(Waterman, b, "complete", new { actualStartAt = At(0, "10:00"), actualHours = 2m }));
    }

}

/// <summary>DB seviyesi çakışma engelleri: API'yi atlayıp doğrudan yazılsa bile aynı kaynakta saat çakışması ve operatör çifte rezervasyonu reddedilir.</summary>
public sealed class ReservationDbConstraintTests : Faz8TestBase
{
    private async Task Row(Guid resource, ResourceKind kind, ApiFactory.TestUser farmer, DateTimeOffset s, DateTimeOffset e, ReservationStatus status, Guid? op = null)
    {
        var row = new Reservation
        {
            Id = Guid.CreateVersion7(), ResourceId = resource, RequestedResourceId = resource, Kind = kind, HouseholdId = farmer.HouseholdId!.Value, Status = status,
            StartAt = s, EndAt = e, RequestedStartAt = s, RequestedEndAt = e, RequestedByUserId = farmer.UserId, RequestedAt = F.Clock.GetUtcNow(),
            DecidedByUserId = status is ReservationStatus.Approved or ReservationStatus.Completed ? farmer.UserId : null, OperatorUserId = op,
        };
        await F.WithDb(async (db, _) => { db.Reservations.Add(row); await db.SaveChangesAsync(); });
    }

    private static async Task<string> ConstraintOf(Func<Task> insert)
    {
        var ex = await Assert.ThrowsAnyAsync<DbUpdateException>(insert);
        var pg = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, pg.SqlState);
        return pg.ConstraintName!;
    }

    [DbFact]
    public async Task Overlapping_pending_or_approved_ranges_on_one_resource_are_rejected_by_the_exclusion_constraint()
    {
        var f = await Farmer();
        var well = await NewWell(); var other = await NewWell();
        await Row(well, ResourceKind.Well, f, At(1, "10:00"), At(1, "12:00"), ReservationStatus.Pending);
        Assert.Equal("ex_reservations_resource_range", await ConstraintOf(() => Row(well, ResourceKind.Well, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Approved)));
        Assert.Equal("ex_reservations_resource_range", await ConstraintOf(() => Row(well, ResourceKind.Well, f, At(1, "10:00"), At(1, "12:00"), ReservationStatus.Pending)));
        await Row(well, ResourceKind.Well, f, At(1, "12:00"), At(1, "14:00"), ReservationStatus.Approved); // [) bitişik serbest
        await Row(other, ResourceKind.Well, f, At(1, "10:00"), At(1, "12:00"), ReservationStatus.Approved); // başka kaynak
        // saati tutmayan durumlar çakışabilir (gerçek kullanım ayrı alandır)
        await Row(well, ResourceKind.Well, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Cancelled);
        await Row(well, ResourceKind.Well, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Rejected);
        await Row(well, ResourceKind.Well, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Expired);
    }

    [DbFact]
    public async Task One_operator_cannot_hold_two_overlapping_approved_jobs()
    {
        var f = await Farmer();
        var m1 = await NewMachine(); var m2 = await NewMachine();
        await Row(m1, ResourceKind.Machine, f, At(1, "10:00"), At(1, "12:00"), ReservationStatus.Approved, Operator.UserId);
        Assert.Equal("ex_reservations_operator_range", await ConstraintOf(() => Row(m2, ResourceKind.Machine, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Approved, Operator.UserId)));
        await Row(m2, ResourceKind.Machine, f, At(1, "11:00"), At(1, "13:00"), ReservationStatus.Approved, Operator2.UserId); // başka operatör
        await Row(m2, ResourceKind.Machine, f, At(1, "13:00"), At(1, "15:00"), ReservationStatus.Approved, Operator.UserId); // aynı operatör, çakışmayan saat
    }
}

/// <summary>Faz 8 inceleme düzeltmeleri: makinede açık talep sınırı, yönetim kurulu salt okuma, onayda gerekçe, operatör, gizlilik, uç tarihler.</summary>
public sealed class ReservationReviewTests : Faz8TestBase
{
    [DbFact]
    public async Task A_household_may_hold_at_most_two_open_requests_on_one_machine_and_only_staff_can_exceed_it_with_a_reason()
    {
        var farmer = await Farmer();
        var m1 = await NewMachine(); var m2 = await NewMachine();
        var first = await Pending(farmer, m1, At(1, "06:00"), At(1, "07:00"));
        await Pending(farmer, m1, At(2, "06:00"), At(2, "07:00"));
        var third = await Req(farmer, m1, At(3, "06:00"), At(3, "07:00"));
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        var body = await Body(third);
        Assert.Equal("reservation_open_limit", body.GetProperty("code").GetString());
        Assert.False(body.GetProperty("canOverride").GetBoolean());
        Assert.True(body.GetProperty("openLimit").GetBoolean());
        Assert.False(body.GetProperty("maxDuration").GetBoolean());
        Assert.Equal("reservation_open_limit", await ErrorCode(await Req(farmer, m1, At(3, "06:00"), At(3, "07:00"), overrideReason: "çiftçi gerekçe yazsa da aşamaz")));

        await Ok(await Req(farmer, m2, At(3, "06:00"), At(3, "07:00"))); // başka makine bağımsız
        var well = await NewWell();
        await Ok(await Req(farmer, well, At(3, "06:00"), At(3, "07:00"))); // su için sınır yok

        // çalışan: gerekçesiz 409 (canOverride), gerekçeyle geçer ve işaretlenir
        var noReason = await Body(await Req(Operator, m1, At(3, "06:00"), At(3, "07:00"), farmer.HouseholdId));
        Assert.Equal(("reservation_open_limit", true), (noReason.GetProperty("code").GetString(), noReason.GetProperty("canOverride").GetBoolean()));
        var forced = (await Ok(await Req(Operator, m1, At(3, "06:00"), At(3, "07:00"), farmer.HouseholdId, "Büyük arazi, üçüncü iş gerekli"))).GetProperty("reservation");
        Assert.True(forced.GetProperty("exceededLimit").GetBoolean());
        Assert.True(forced.GetProperty("exceededOpenLimit").GetBoolean());
        Assert.False(forced.GetProperty("exceededMaxDuration").GetBoolean());
        Assert.Contains((await Ok(await As(Operator).GetAsync("/api/reservations/requests?exceededOnly=true"))).GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetGuid() == forced.GetProperty("id").GetGuid());

        // iptal edilen açık sayılmaz
        await Ok(await Act(farmer, first, "cancel"));
        var f2 = await Farmer();
        await Pending(f2, m1, At(5, "06:00"), At(5, "07:00"));
        await Pending(f2, m1, At(6, "06:00"), At(6, "07:00"));
        Assert.Equal("reservation_open_limit", await ErrorCode(await Req(f2, m1, At(7, "06:00"), At(7, "07:00"))));
    }

    [DbFact]
    public async Task The_open_request_limit_holds_under_parallel_requests_and_is_a_board_setting()
    {
        var farmer = await Farmer();
        var machine = await NewMachine();
        var results = await Task.WhenAll(Enumerable.Range(1, 6).Select(d => Req(farmer, machine, At(d, "06:00"), At(d, "07:00"))));
        Assert.Equal(2, results.Count(r => r.IsSuccessStatusCode));
        foreach (var r in results.Where(x => !x.IsSuccessStatusCode)) Assert.Equal("reservation_open_limit", await ErrorCode(r));
        Assert.Equal(2, await F.WithDb((db, _) => db.Reservations.CountAsync(x => x.HouseholdId == farmer.HouseholdId && x.ResourceId == machine)));

        Assert.Equal(2, (await Ok(await As(farmer).GetAsync("/api/reservations/settings"))).GetProperty("machineMaxOpenRequests").GetInt32());
        var put = new { waterMaxHours = 4m, waterMinGapHours = 240, horizonDays = 30, farmerCancelHoursBefore = 12 };
        Assert.Equal(2, (await Ok(await As(Board).PutAsJsonAsync("/api/reservations/settings", put))).GetProperty("machineMaxOpenRequests").GetInt32()); // verilmezse korunur
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Operator).PutAsJsonAsync("/api/reservations/settings", new { put.waterMaxHours, put.waterMinGapHours, put.horizonDays, put.farmerCancelHoursBefore, machineMaxOpenRequests = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/reservations/settings", new { put.waterMaxHours, put.waterMinGapHours, put.horizonDays, put.farmerCancelHoursBefore, machineMaxOpenRequests = 0 })).StatusCode);
        await Ok(await As(Board).PutAsJsonAsync("/api/reservations/settings", new { put.waterMaxHours, put.waterMinGapHours, put.horizonDays, put.farmerCancelHoursBefore, machineMaxOpenRequests = 1 }));
        var f2 = await Farmer();
        var m2 = await NewMachine();
        await Pending(f2, m2, At(1, "06:00"), At(1, "07:00"));
        Assert.Equal("reservation_open_limit", await ErrorCode(await Req(f2, m2, At(2, "06:00"), At(2, "07:00"))));
    }

    [DbFact]
    public async Task Moving_a_machine_job_to_another_machine_at_approval_checks_the_open_limit_without_counting_itself()
    {
        var farmer = await Farmer();
        var m1 = await NewMachine(); var m2 = await NewMachine();
        await Pending(farmer, m2, At(2, "06:00"), At(2, "07:00"));
        await Pending(farmer, m2, At(3, "06:00"), At(3, "07:00"));
        var moving = await Pending(farmer, m1, At(4, "06:00"), At(4, "07:00"));
        var denied = await Body(await Act(Operator, moving, "approve", new { resourceId = m2, operatorUserId = Operator2.UserId }));
        Assert.Equal(("reservation_open_limit", true), (denied.GetProperty("code").GetString(), denied.GetProperty("canOverride").GetBoolean()));
        var forced = await Ok(await Act(Operator, moving, "approve", new { resourceId = m2, operatorUserId = Operator2.UserId, overrideReason = "Diğer makine boş" }));
        Assert.Equal(m2, forced.GetProperty("resourceId").GetGuid());
        Assert.True(forced.GetProperty("exceededOpenLimit").GetBoolean());

        // aynı makinede onay (taşıma yok): kendisi sayılmaz, denetim gerekmez
        var f2 = await Farmer();
        var a = await Pending(f2, m1, At(5, "06:00"), At(5, "07:00"));
        await Pending(f2, m1, At(6, "06:00"), At(6, "07:00"));
        Assert.Equal("Approved", (await Ok(await Act(Operator, a, "approve", new { operatorUserId = Operator2.UserId, startAt = At(5, "08:00"), endAt = At(5, "09:00") }))).GetProperty("status").GetString());
    }

    [DbFact]
    public async Task The_board_reads_calendar_list_detail_and_corrections_for_both_kinds_but_cannot_act()
    {
        var farmer = await Farmer();
        var well = await NewWell(); var machine = await NewMachine();
        await SetPrice(await PriceCodeOf(machine), 60m);
        var over = await Ok(await Req(Waterman, well, At(1, "10:00"), At(1, "15:00"), farmer.HouseholdId, "Gerekçe: büyük tarla"));
        var overId = over.GetProperty("reservation").GetProperty("id").GetGuid();
        var mJob = await Pending(farmer, machine, At(0, "08:00"), At(0, "10:00"));
        await Ok(await Act(Operator, mJob, "approve", new { operatorUserId = Operator2.UserId }));
        AdvanceTo(At(0, "11:00"));
        await Ok(await Act(Operator, mJob, "complete", new { actualStartAt = At(0, "08:00"), actualHours = 2m }));
        await Ok(await Act(Operator, mJob, "correct", new { actualStartAt = At(0, "08:00"), actualHours = 2.5m, reason = "yarım saat daha" }));

        // okuma: takvim (iki tür), liste (süzgeçler), ayrıntı + düzeltme geçmişi, personele özel alanlar
        var calendar = await Ok(await As(Board).GetAsync($"/api/reservations/calendar?from={Q(At(0, "00:00"))}&to={Q(At(3, "00:00"))}"));
        Assert.Equal(new[] { "Machine", "Well" }, calendar.EnumerateArray().Select(x => x.GetProperty("kind").GetString()).Distinct().OrderBy(x => x));
        var exceeded = await Ok(await As(Board).GetAsync("/api/reservations/requests?exceededOnly=true"));
        var item = Assert.Single(exceeded.GetProperty("items").EnumerateArray());
        Assert.Equal(overId, item.GetProperty("id").GetGuid());
        Assert.Equal("Gerekçe: büyük tarla", item.GetProperty("exceedReason").GetString());
        Assert.Equal(0, (await Ok(await As(Board).GetAsync("/api/reservations/requests?selfApprovedOnly=true"))).GetProperty("totalCount").GetInt32());
        var detail = await Ok(await As(Board).GetAsync($"/api/reservations/requests/{mJob}"));
        Assert.Equal(1, detail.GetProperty("corrections").GetArrayLength());
        var dto = detail.GetProperty("reservation");
        Assert.All(new[] { "canCancel", "canApprove", "canComplete", "canMarkNotUsed", "canCorrect", "canChangeOperator" }, f => Assert.False(dto.GetProperty(f).GetBoolean()));
        Assert.False((await Ok(await As(Board).GetAsync($"/api/reservations/requests/{overId}"))).GetProperty("reservation").GetProperty("canCancel").GetBoolean());

        // işlem yetkisi yok: iptal (EnsureCanView'den geçse de), onay, red, talep, kullanım, düzeltme, operatör
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Board, overId, "cancel", new { reason = "yönetim kurulu iptal etmeye çalışıyor" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Board, overId, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Board, overId, "reject", new { reason = "yetkisiz red" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Board, mJob, "correct", new { actualStartAt = At(0, "08:00"), actualHours = 3m, reason = "yetkisiz düzeltme" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Board, mJob, "operator", new { operatorUserId = Operator.UserId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Req(Board, well, At(2, "10:00"), At(2, "12:00"), farmer.HouseholdId)).StatusCode);
        Assert.Equal("Pending", (await Res(overId)).Status.ToString());
        // sıradan çiftçi hâlâ başkasınınkini ve listeyi göremez
        Assert.Equal(HttpStatusCode.Forbidden, (await As(await Farmer()).GetAsync("/api/reservations/requests?exceededOnly=true")).StatusCode);
    }

    [DbFact]
    public async Task Approval_keeps_the_old_override_only_for_the_same_kind_without_greater_severity()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var second = await F.CreateUser(["waterman"]);
        var id = await Pending(Waterman, well, At(10, "10:00"), At(10, "15:00"), farmer.HouseholdId, "İlk gerekçe");
        var before = await Res(id);
        Assert.Equal((true, false, 5m), (before.ExceedMaxDuration, before.ExceedMinGap, before.ExceededHours ?? 0m));

        // aynı tür (süre), şiddet aynı: ikinci onaylayan gerekçe yazmadan onaylar; eski gerekçe ve eski aşımı yapan korunur
        var kept = await Ok(await Act(second, id, "approve", new { startAt = At(11, "10:00"), endAt = At(11, "15:00") }));
        Assert.Equal("İlk gerekçe", kept.GetProperty("exceedReason").GetString());
        Assert.Equal((await Res(id)).ExceededByUserId, Waterman.UserId);

        // şiddet artarsa (6 saat) onaylayandan gerekçe istenir; verince aşımı yapan onaylayan olur
        var f2 = await Farmer();
        var id2 = await Pending(Waterman, well, At(12, "10:00"), At(12, "15:00"), f2.HouseholdId, "Büyük sulama");
        var denied = await Body(await Act(second, id2, "approve", new { startAt = At(12, "10:00"), endAt = At(12, "16:00") }));
        Assert.Equal(("reservation_max_duration", true), (denied.GetProperty("code").GetString(), denied.GetProperty("canOverride").GetBoolean()));
        var reissued = await Ok(await Act(second, id2, "approve", new { startAt = At(12, "10:00"), endAt = At(12, "16:00"), overrideReason = "Onaylayan gerekçesi" }));
        Assert.Equal("Onaylayan gerekçesi", reissued.GetProperty("exceedReason").GetString());
        var row = await Res(id2);
        Assert.Equal((second.UserId, 6m), (row.ExceededByUserId, row.ExceededHours));

        // yeni tür (ara süresi) doğarsa eski süre gerekçesi geçmez
        var f3 = await Farmer();
        await Pending(f3, well, At(20, "08:00"), At(20, "10:00")); // aynı hane, aynı kuyu
        var id3 = await Pending(Waterman, well, At(26, "08:00"), At(26, "13:00"), f3.HouseholdId, "Süre gerekçesi"); // 5 saat: süre aşımı; ara 6 gün yetersiz de
        Assert.True((await Res(id3)).ExceedMinGap);
        var shorter = await Ok(await Act(second, id3, "approve", new { startAt = At(26, "08:00"), endAt = At(26, "11:00") })); // süre uygun, ara süresi hâlâ ihlal: tür alt küme
        Assert.Equal("Süre gerekçesi", shorter.GetProperty("exceedReason").GetString());

        // ihlal tamamen kalkarsa işaret ve gerekçe temizlenir
        var f5 = await Farmer();
        var id5 = await Pending(Waterman, well, At(14, "10:00"), At(14, "15:00"), f5.HouseholdId, "Geçici gerekçe");
        var cleared = await Ok(await Act(second, id5, "approve", new { startAt = At(14, "10:00"), endAt = At(14, "13:00") }));
        Assert.True(cleared.GetProperty("status").GetString() == "Approved" && !cleared.GetProperty("exceededLimit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("exceedReason").ValueKind);
        var clearedRow = await Res(id5);
        Assert.False(clearedRow.ExceedMaxDuration || clearedRow.ExceedMinGap || clearedRow.ExceedOpenLimit);
    }

    [DbFact]
    public async Task Changing_the_operator_is_rejected_after_the_job_ended_and_flags_self_approval()
    {
        var self = await F.CreateUser(["machine-operator"], withHousehold: true);
        var machine = await NewMachine();
        var job = await Pending(self, machine, At(0, "07:00"), At(0, "09:00")); // kendi hanesi için
        await Ok(await Act(self, job, "approve", new { operatorUserId = Operator2.UserId }));
        var changed = await Ok(await Act(self, job, "operator", new { operatorUserId = Operator.UserId }));
        Assert.Equal(Operator.UserId, changed.GetProperty("operatorUserId").GetGuid());
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "ChangeReservationOperatorCommand" && a.ActorUserId == self.UserId && a.IsSelfApproval)));

        var other = await Farmer();
        var otherJob = await ApprovedMachine(other, machine, At(0, "10:00"), At(0, "12:00"));
        await Ok(await Act(Operator, otherJob, "operator", new { operatorUserId = Operator2.UserId }));
        Assert.False(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "ChangeReservationOperatorCommand" && a.ActorUserId == Operator.UserId && a.IsSelfApproval)));
        AdvanceTo(At(0, "12:30"));
        var late = await Act(Operator, otherJob, "operator", new { operatorUserId = Operator.UserId });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("reservation_invalid_state", await ErrorCode(late));
        Assert.Equal(Operator2.UserId, (await Res(otherJob)).OperatorUserId);
    }

    [DbFact]
    public async Task Pool_status_author_and_note_and_resource_notes_are_visible_to_personnel_only()
    {
        var farmer = await Farmer();
        var pool = await NewPool("Havuz Gizli");
        var well = await NewWell(pool);
        await Ok(await As(Board).PutAsJsonAsync($"/api/reservations/resources/{well}", new { name = "Kuyu Gizli", isActive = true, poolId = pool, note = "İç not: vana arızalı" }));
        await Ok(await As(Waterman).PostAsJsonAsync($"/api/reservations/pools/{pool}/status", new { status = "Low", note = "Pompa yavaş, kişisel not" }));

        var asFarmer = (await Ok(await As(farmer).GetAsync("/api/reservations/pools"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == pool);
        Assert.Equal("Low", asFarmer.GetProperty("waterStatus").GetString()); // durum herkese
        Assert.Equal(JsonValueKind.Null, asFarmer.GetProperty("statusChangedByName").ValueKind);
        Assert.Equal(JsonValueKind.Null, asFarmer.GetProperty("statusNote").ValueKind);
        var asStaff = (await Ok(await As(Waterman).GetAsync("/api/reservations/pools"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == pool);
        Assert.False(string.IsNullOrEmpty(asStaff.GetProperty("statusChangedByName").GetString()));
        Assert.Equal("Pompa yavaş, kişisel not", asStaff.GetProperty("statusNote").GetString());
        var asBoard = (await Ok(await As(Board).GetAsync("/api/reservations/pools"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == pool);
        Assert.Equal("Pompa yavaş, kişisel not", asBoard.GetProperty("statusNote").GetString());

        var resFarmer = (await Ok(await As(farmer).GetAsync("/api/reservations/resources"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == well);
        Assert.Equal(JsonValueKind.Null, resFarmer.GetProperty("note").ValueKind);
        var resStaff = (await Ok(await As(Waterman).GetAsync("/api/reservations/resources"))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == well);
        Assert.Equal("İç not: vana arızalı", resStaff.GetProperty("note").GetString());
        var avail = await Ok(await As(farmer).GetAsync($"/api/reservations/availability?resourceId={well}&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}"));
        Assert.Equal(JsonValueKind.Null, avail.GetProperty("resource").GetProperty("note").ValueKind);
    }

    [DbFact]
    public async Task Edge_dates_return_400_not_500_and_names_are_limited_so_the_approval_sms_fits()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Waterman).GetAsync("/api/reservations/requests?to=9999-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Waterman).GetAsync("/api/reservations/requests?from=0001-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Waterman).GetAsync($"/api/reservations/calendar?from={Uri.EscapeDataString("0001-01-01T00:00:00+03:00")}&to={Uri.EscapeDataString("0001-01-05T00:00:00+03:00")}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Waterman).GetAsync("/api/reservations/requests?from=2026-01-01&to=2099-12-31")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Machine", name = new string('M', 61) })).StatusCode);
        await Ok(await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Machine", name = new string('M', 60) }));
    }

    [DbFact]
    public async Task The_calendar_never_truncates_silently()
    {
        var farmer = await Farmer();
        var well = await NewWell();
        var rows = Enumerable.Range(0, 501).Select(i => new Reservation
        {
            Id = Guid.CreateVersion7(), ResourceId = well, RequestedResourceId = well, Kind = ResourceKind.Well, HouseholdId = farmer.HouseholdId!.Value, Status = ReservationStatus.Cancelled,
            StartAt = At(1, "10:00"), EndAt = At(1, "11:00"), RequestedStartAt = At(1, "10:00"), RequestedEndAt = At(1, "11:00"), RequestedByUserId = farmer.UserId, RequestedAt = F.Clock.GetUtcNow(),
            CancelledByUserId = farmer.UserId, CancelledAt = F.Clock.GetUtcNow(),
        }).ToList();
        await F.WithDb(async (db, _) => { db.Reservations.AddRange(rows); await db.SaveChangesAsync(); });
        string Url() => $"/api/reservations/calendar?kind=Well&includeClosed=true&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}";
        var tooMany = await As(Waterman).GetAsync(Url());
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("daraltın", (await Body(tooMany)).GetProperty("detail").GetString());
        var narrowed = await As(Waterman).GetAsync($"/api/reservations/calendar?kind=Well&includeClosed=false&from={Q(At(1, "00:00"))}&to={Q(At(2, "00:00"))}");
        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
        await F.WithDb((db, _) => db.Reservations.Where(r => r.Id == rows[0].Id).ExecuteDeleteAsync());
        Assert.Equal(500, (await Ok(await As(Waterman).GetAsync(Url()))).GetArrayLength());
    }

    [DbFact]
    public async Task Lazy_expiry_during_a_request_writes_the_same_system_audit_record_as_the_worker()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var well = await NewWell();
        await Pending(f1, well, At(1, "10:00"), At(1, "14:00"));
        AdvanceTo(At(1, "11:00"));
        await Ok(await Req(f2, well, At(1, "12:00"), At(1, "14:00"))); // eskiyi tembelce düşürür
        var logs = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "RezervasyonSureDolumu" && a.OnBehalfOfHouseholdId == f1.HouseholdId).ToListAsync());
        var log = Assert.Single(logs);
        Assert.Null(log.ActorUserId); // sistem
        Assert.True(log.Success);
        Assert.Contains("sistem", log.Note);
        Assert.Equal(0, await RunExpiry()); // işçi tekrar yazmaz
        Assert.Single(await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "RezervasyonSureDolumu" && a.OnBehalfOfHouseholdId == f1.HouseholdId).ToListAsync()));
    }
}
