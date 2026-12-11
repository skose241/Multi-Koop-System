import { ApiError } from '../api/errors';
import { sqliteFaults } from '../test/nodeSqlite';
import {
  FakeServer,
  USER_A,
  USER_B,
  makePackage,
  newRow,
  openTestRepo,
} from '../test/offlineHarness';
import { lastSyncKey, type OfflineRepo } from './repo';
import { SyncEngine, type SyncSession } from './syncEngine';

const NOW = new Date('2026-12-10T08:00:00Z');

async function setup(opts: { maxBatchSize?: number } = {}) {
  const t = await openTestRepo();
  await t.repo.savePackage(USER_A, makePackage({ maxBatchSize: opts.maxBatchSize ?? 200 }));
  const server = new FakeServer();
  const session: { current: SyncSession | null } = { current: { userId: USER_A, epoch: 1 } };
  const timers: { fn: () => void; ms: number }[] = [];
  const build = (repo: OfflineRepo, send = server.send) =>
    new SyncEngine({
      repo,
      send,
      getSession: () => session.current,
      now: () => NOW,
      setTimer: (fn, ms) => {
        const entry = { fn, ms };
        timers.push(entry);
        return entry;
      },
      clearTimer: (h) => {
        const i = timers.indexOf(h as never);
        if (i >= 0) timers.splice(i, 1);
      },
    });
  return { ...t, server, session, timers, engine: build(t.repo), build };
}

const add = async (repo: OfflineRepo, over: Parameters<typeof newRow>[0] = {}) => {
  const row = newRow(over);
  await repo.insertQueue(row);
  return row;
};

describe('eşitleme motoru', () => {
  it('internetsiz kayıt + yeniden başlatma + eşitleme: kayıt kaybolmaz, bir kez yazılır', async () => {
    const s = await setup();
    const a = await add(s.repo);
    s.server.mode = 'network-before';
    const r1 = await s.engine.trigger();
    expect(r1.network).toBe(true);
    // Uygulama kapanıp açıldı: yeni motor ve yeni bağlantı, aynı veritabanı.
    s.engine.dispose();
    const repo2 = await s.reopen();
    expect(await repo2.listQueue(USER_A)).toMatchObject([
      { clientId: a.clientId, sendStarted: true },
    ]);
    s.server.mode = null;
    const r2 = await s.build(repo2).trigger();
    expect(r2.sent).toBe(1);
    expect(s.server.records).toHaveLength(1);
    expect(await repo2.listQueue(USER_A)).toEqual([]);
    // Sunucu kaydı yerel görünüme işlendi.
    const pkg = await repo2.getPackage(USER_A);
    expect(pkg?.records).toMatchObject([{ householdId: 'h1', kg: '12.5', recordedByMe: true }]);
    expect(await repo2.getMeta(lastSyncKey(USER_A))).toBe(NOW.toISOString());
  });

  it('yanıtı kaybolan gönderim AYNI clientId ve AYNI veriyle tekrarlanır; çift kayıt oluşmaz', async () => {
    const s = await setup();
    const a = await add(s.repo);
    s.server.mode = 'network-after'; // sunucu yazdı, yanıt kayboldu
    await s.engine.trigger();
    expect(s.server.records).toHaveLength(1);
    expect(await s.repo.listQueue(USER_A)).toHaveLength(1);
    s.server.mode = null;
    const r = await s.engine.trigger();
    expect(r.sent).toBe(1);
    expect(s.server.records).toHaveLength(1);
    expect(s.server.calls).toHaveLength(2);
    expect(s.server.calls[1]!.items).toEqual(s.server.calls[0]!.items);
    expect(s.server.calls[1]!.items[0]!.clientId).toBe(a.clientId);
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
  });

  it.each([401, 403, 400])(
    'yanıtı kaybolmuş kayıt, sonraki denemede %i alsa da silinemez/değiştirilemez (sunucuda yazılı olabilir)',
    async (status) => {
      const s = await setup();
      const lost = await add(s.repo);
      s.server.mode = 'network-after'; // sunucu yazdı, yanıt kayboldu
      await s.engine.trigger();
      // Sonradan girilen, hiç denenmemiş kayıt: onun işareti geri alınır.
      const fresh = await add(s.repo, { householdId: 'h2' });
      s.server.mode = { status };
      await s.engine.trigger();
      const edit = { kg: '99', source: 'Manual' as const, deviceReadingId: null, measuredAt: '' };
      expect(await s.repo.deleteUnsent(USER_A, lost.clientId)).toBe(false);
      expect(await s.repo.updateUnsent(USER_A, lost.clientId, edit)).toBe(false);
      if (status !== 400) {
        expect(await s.repo.getQueueRow(USER_A, fresh.clientId)).toMatchObject({
          status: 'pending',
          sendStarted: false,
        });
        // Oturum geri gelince aynı kayıt "zaten vardı" ile kapanır.
        s.server.mode = null;
        expect((await s.engine.trigger()).sent).toBe(2);
        expect(s.server.records).toHaveLength(2);
      }
    },
  );

  it('kısmi başarı + çakışma: her satır kendi sonucuyla işlenir', async () => {
    const s = await setup();
    const ok = await add(s.repo, { householdId: 'h1' });
    const conflict = await add(s.repo, {
      householdId: 'h2',
      memberNo: '1002',
      displayName: 'Işık Şahin',
      kg: '8',
    });
    const price = await add(s.repo, { householdId: 'h3', collectionDate: '2026-12-09' });
    s.server.seed({
      clientId: 'x',
      householdId: 'h2',
      date: '2026-12-10',
      session: 'Morning',
      kg: 30,
      by: USER_A,
    });
    s.server.priceDefined = false;
    // h1 için fiyat gerekir: önce h1'i fiyatlı yazdıralım -> fiyat tanımlı değilken hepsi bekler; çakışma yine çakışmadır.
    const r = await s.engine.trigger();
    expect(r).toMatchObject({ sent: 0, conflicts: 1, transient: 2 });
    s.server.priceDefined = true;
    const r2 = await s.engine.trigger();
    expect(r2.sent).toBe(2);
    const rows = await s.repo.listQueue(USER_A);
    expect(rows.map((x) => x.clientId)).toEqual([conflict.clientId]);
    expect(rows[0]).toMatchObject({
      status: 'problem',
      problemKind: 'conflict',
      kg: '8',
      existingKg: '30',
      existingRecordedByMe: true,
      sendStarted: false,
    });
    expect(
      [ok.clientId, price.clientId].every((id) => s.server.records.some((x) => x.clientId === id)),
    ).toBe(true);
    // Sunucudaki geçerli kayıt yerel görünüme işlendi
    const pkg = await s.repo.getPackage(USER_A);
    expect(pkg?.records.find((x) => x.householdId === 'h2')).toMatchObject({
      kg: '30',
      recordedByMe: true,
    });
  });

  it('fiyat yok -> bekler (neden görünür) -> artan aralıkla yeniden denenir -> fiyat gelince gider', async () => {
    const s = await setup();
    const a = await add(s.repo);
    s.server.priceDefined = false;
    const r = await s.engine.trigger();
    expect(r.transient).toBe(1);
    let [row] = await s.repo.listQueue(USER_A);
    expect(row).toMatchObject({
      status: 'pending',
      sendStarted: false,
      lastErrorCode: 'price_not_defined',
    });
    expect(row?.lastErrorMessage).toContain('fiyat');
    expect(s.timers).toHaveLength(1);
    expect(s.timers[0]!.ms).toBe(15_000);
    // zamanlayıcı: hâlâ fiyat yok -> aralık büyür
    s.timers.shift()!.fn();
    await new Promise((r2) => setTimeout(r2, 30));
    expect(s.timers).toHaveLength(1);
    expect(s.timers[0]!.ms).toBe(30_000);
    s.server.priceDefined = true;
    s.timers.shift()!.fn();
    await new Promise((r2) => setTimeout(r2, 50));
    [row] = await s.repo.listQueue(USER_A);
    expect(row).toBeUndefined();
    expect(s.server.records.map((x) => x.clientId)).toEqual([a.clientId]);
    expect(s.timers).toHaveLength(0);
  });

  it('2 günden eski kayıt: kalıcı hata -> sorunlu, sade neden + muhasebe yönlendirmesi; sonsuz denenmez', async () => {
    const s = await setup();
    await add(s.repo, { collectionDate: '2026-12-06' });
    const r = await s.engine.trigger();
    expect(r.problems).toBe(1);
    const [row] = await s.repo.listQueue(USER_A);
    expect(row).toMatchObject({
      status: 'problem',
      problemKind: 'rejected',
      lastErrorCode: 'milk_backdate_limit',
    });
    expect(row?.lastErrorMessage).toContain('Muhasebeye söyleyin');
    expect(s.timers).toHaveLength(0);
    await s.engine.trigger();
    expect(s.server.calls).toHaveLength(1);
  });

  it('bilinmeyen hata kodu kaybolmaz: sorunlu + "Tekrar gönder"', async () => {
    const s = await setup();
    const a = await add(s.repo);
    s.server.unknownCode = 'yepyeni_kod';
    await s.engine.trigger();
    const [row] = await s.repo.listQueue(USER_A);
    expect(row).toMatchObject({
      status: 'problem',
      problemKind: 'unknown',
      lastErrorCode: 'yepyeni_kod',
    });
    s.server.unknownCode = null;
    expect(await s.repo.retryProblem(USER_A, a.clientId)).toBe(true);
    await s.engine.trigger();
    expect(s.server.records).toHaveLength(1);
  });

  it('eşzamanlı iki tetikleyici TEK gönderim yapar; sürerken gelen istek bir tur daha çalıştırır', async () => {
    const s = await setup();
    await add(s.repo);
    let release!: () => void;
    s.server.gate = new Promise((r) => (release = r));
    const p1 = s.engine.trigger();
    const p2 = s.engine.trigger();
    await new Promise((r) => setTimeout(r, 20));
    expect(s.server.calls).toHaveLength(1);
    // Gönderim sürerken yeni kayıt girildi ve tetikleyici yeniden geldi.
    await add(s.repo, { householdId: 'h2', memberNo: '1002' });
    void s.engine.trigger();
    s.server.gate = null;
    release();
    await Promise.all([p1, p2]);
    expect(s.server.calls).toHaveLength(2); // ikinci tur yalnızca yeni kaydı gönderdi
    expect(s.server.calls[1]!.items).toHaveLength(1);
    expect(s.server.records).toHaveLength(2);
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
  });

  it('gönderim sürerken düzenleme/silme reddedilir; sonuç gelince satır kapanır', async () => {
    const s = await setup();
    const a = await add(s.repo);
    let release!: () => void;
    s.server.gate = new Promise((r) => (release = r));
    const p = s.engine.trigger();
    await new Promise((r) => setTimeout(r, 20));
    const v = {
      kg: '99',
      source: 'Manual' as const,
      deviceReadingId: null,
      measuredAt: a.measuredAt,
    };
    expect(await s.repo.updateUnsent(USER_A, a.clientId, v)).toBe(false);
    expect(await s.repo.deleteUnsent(USER_A, a.clientId)).toBe(false);
    release();
    await p;
    expect(s.server.records[0]?.kg).toBe(12.5);
  });

  it('parçalar maxBatchSize değerini aşmaz', async () => {
    const s = await setup({ maxBatchSize: 2 });
    for (let i = 0; i < 5; i++) await add(s.repo, { householdId: `x${i}`, memberNo: String(i) });
    s.server.maxBatch = 2;
    const r = await s.engine.trigger();
    expect(r.sent).toBe(5);
    expect(s.server.calls.map((c) => c.items.length)).toEqual([2, 2, 1]);
  });

  it('tüm istek 400 alırsa parça bölünür: bozuk satır ayıklanır, diğerleri gider, döngü olmaz', async () => {
    const s = await setup();
    const rows = [];
    for (let i = 0; i < 5; i++)
      rows.push(await add(s.repo, { householdId: `x${i}`, memberNo: String(i) }));
    s.server.poison.add(rows[3]!.clientId);
    const r = await s.engine.trigger();
    expect(r.sent).toBe(4);
    expect(r.problems).toBe(1);
    const left = await s.repo.listQueue(USER_A);
    expect(left).toHaveLength(1);
    expect(left[0]).toMatchObject({
      clientId: rows[3]!.clientId,
      status: 'problem',
      problemKind: 'unknown',
      sendStarted: false,
    });
    expect(s.server.calls.length).toBeLessThan(12);
    const before = s.server.calls.length;
    await s.engine.trigger();
    expect(s.server.calls.length).toBe(before); // sorunlu satır yeniden gönderilmez
  });

  it('401: kuyruk aynen kalır, işaret kalkar (istek işlenmedi), yeniden denenmez', async () => {
    const s = await setup();
    await add(s.repo);
    s.server.mode = { status: 401 };
    const r = await s.engine.trigger();
    expect(r.auth).toBe(true);
    const [row] = await s.repo.listQueue(USER_A);
    expect(row).toMatchObject({ status: 'pending', sendStarted: false });
    expect(s.timers).toHaveLength(0);
  });

  it('5xx / 429: sonuç belirsiz, işaret kalır, artan aralıkla yeniden denenir', async () => {
    for (const status of [500, 503, 429]) {
      const s = await setup();
      await add(s.repo);
      s.server.mode = { status };
      const r = await s.engine.trigger();
      expect(r.server).toBe(true);
      const [row] = await s.repo.listQueue(USER_A);
      expect(row).toMatchObject({
        status: 'pending',
        sendStarted: true,
        lastErrorCode: `http_${status}`,
      });
      expect(s.timers).toHaveLength(1);
    }
  });

  it('yanıtta bulunmayan satır bekleyen kalır', async () => {
    const s = await setup();
    const a = await add(s.repo);
    const b = await add(s.repo, { householdId: 'h2', memberNo: '1002' });
    const send = async (req: Parameters<FakeServer['send']>[0]) => {
      const full = await s.server.send(req);
      return { ...full, results: full.results.filter((x) => x.clientId === a.clientId) };
    };
    const r = await s.build(s.repo, send).trigger();
    expect(r).toMatchObject({ sent: 1, missing: 1 });
    const left = await s.repo.listQueue(USER_A);
    expect(left.map((x) => x.clientId)).toEqual([b.clientId]);
    expect(left[0]?.status).toBe('pending');
  });

  it('sonuç clientId ile eşleşir (büyük/küçük harf ve sıra önemsiz)', async () => {
    const s = await setup();
    const a = await add(s.repo, { clientId: 'AAAAAAAA-0000-4000-8000-000000000001' });
    const b = await add(s.repo, {
      householdId: 'h2',
      memberNo: '1002',
      clientId: 'BBBBBBBB-0000-4000-8000-000000000002',
    });
    const send = async (req: Parameters<FakeServer['send']>[0]) => {
      const full = await s.server.send(req);
      return {
        ...full,
        results: [...full.results]
          .reverse()
          .map((x) => ({ ...x, clientId: x.clientId.toLowerCase() })),
      };
    };
    const r = await s.build(s.repo, send).trigger();
    expect(r.sent).toBe(2);
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
    expect([a, b]).toHaveLength(2);
  });

  it('gelecekte kalan measuredAt GÖNDERİLMEZ (alan boş), geçmiştekiyle ve cihaz okumasıyla birlikte', async () => {
    const s = await setup();
    await add(s.repo, { measuredAt: '2026-12-10T09:00:00.000Z' }); // NOW 08:00Z -> gelecekte
    await add(s.repo, {
      householdId: 'h2',
      memberNo: '1002',
      measuredAt: '2026-12-10T07:00:00.000Z',
      source: 'Device',
      deviceReadingId: 'rd-1',
    });
    await s.engine.trigger();
    const items = s.server.calls[0]!.items;
    expect(items.find((i) => i.householdId === 'h1')?.measuredAt).toBeNull();
    expect(items.find((i) => i.householdId === 'h2')).toMatchObject({
      measuredAt: '2026-12-10T07:00:00.000Z',
      source: 'Device',
      deviceReadingId: 'rd-1',
      kg: 12.5,
    });
  });

  it('oturum yoksa (doğrulanmamış) hiçbir şey gönderilmez ve kuyruk dokunulmaz', async () => {
    const s = await setup();
    await add(s.repo);
    s.session.current = null;
    const r = await s.engine.trigger();
    expect(r.noSession).toBe(true);
    expect(s.server.calls).toHaveLength(0);
    expect((await s.repo.listQueue(USER_A))[0]).toMatchObject({ sendStarted: false, attempts: 0 });
  });

  it('başka kullanıcı girince eski kullanıcının satırları yeni belirteçle GÖNDERİLMEZ', async () => {
    const s = await setup();
    await add(s.repo, { userId: USER_A });
    await add(s.repo, { userId: USER_B, householdId: 'h2' });
    s.session.current = { userId: USER_B, epoch: 2 };
    const r = await s.engine.trigger();
    expect(r.sent).toBe(1);
    expect(s.server.calls).toHaveLength(1);
    expect(s.server.calls[0]!.items.map((i) => i.householdId)).toEqual(['h2']);
    expect(await s.repo.listQueue(USER_A)).toHaveLength(1);
    expect(await s.repo.listQueue(USER_B)).toHaveLength(0);
  });

  it('gönderim sırasında oturum değişirse sonraki parçalar gönderilmez; uçuştaki yanıt yine işlenir', async () => {
    const s = await setup({ maxBatchSize: 1 });
    await add(s.repo);
    await add(s.repo, { householdId: 'h2', memberNo: '1002' });
    await add(s.repo, { householdId: 'h3', memberNo: '1003' });
    let release!: () => void;
    s.server.gate = new Promise((r) => (release = r));
    const p = s.engine.trigger();
    await new Promise((r) => setTimeout(r, 20));
    expect(s.server.calls).toHaveLength(1);
    s.session.current = { userId: USER_B, epoch: 2 }; // çıkış + başka kullanıcı girişi
    s.server.gate = null;
    release();
    const r = await p;
    expect(r.stale).toBe(true);
    expect(s.server.calls).toHaveLength(1); // 2. ve 3. parça gönderilmedi
    expect(s.server.records).toHaveLength(1);
    const left = await s.repo.listQueue(USER_A);
    expect(left).toHaveLength(2); // yazılan kayıt kuyruktan çıktı, kalanlar duruyor
    expect(left.every((x) => !x.sendStarted)).toBe(true);
  });

  it('yerel yazma hatasında sonuç uygulanamaz: satır kalır, sonraki turda AlreadyExisted ile kapanır (çift kayıt yok)', async () => {
    const s = await setup();
    await add(s.repo);
    sqliteFaults.failWrites = 1;
    sqliteFaults.match = /DELETE FROM queue/;
    const r = await s.engine.trigger();
    expect(r.dbError).toBe(true);
    expect(await s.repo.listQueue(USER_A)).toHaveLength(1);
    const r2 = await s.engine.trigger();
    expect(r2.sent).toBe(1);
    expect(s.server.records).toHaveLength(1);
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
  });

  it('ApiError olmayan beklenmedik hata da kaydı kaybettirmez', async () => {
    const s = await setup();
    await add(s.repo);
    const send = async () => {
      throw new TypeError('beklenmedik');
    };
    const r = await s.build(s.repo, send).trigger();
    expect(r.network).toBe(true);
    expect(await s.repo.listQueue(USER_A)).toHaveLength(1);
    expect(new ApiError({ status: 0 }).isNetworkError).toBe(true);
  });

  it.each([401, 403])(
    'gövdesiz %i: istek işlenmedi; satır kilitlenmez, düzenlenebilir ve silinebilir kalır',
    async (status) => {
      const s = await setup();
      const a = await add(s.repo);
      s.server.mode = { status, codeless: true };
      const r = await s.engine.trigger();
      expect(r.auth).toBe(true);
      expect(await s.repo.listQueue(USER_A)).toMatchObject([
        { status: 'pending', sendStarted: false, maybeWritten: false },
      ]);
      expect(await s.repo.deleteUnsent(USER_A, a.clientId)).toBe(true);
    },
  );

  it('gövdesiz 413: istek büyük gelmiştir, parça bölünür', async () => {
    const s = await setup();
    await add(s.repo);
    await add(s.repo, { householdId: 'h2' });
    const sizes: number[] = [];
    const send: typeof s.server.send = (req) => {
      sizes.push(req.items.length);
      return req.items.length > 1
        ? Promise.reject(new ApiError({ status: 413 }))
        : s.server.send(req);
    };
    expect((await s.build(s.repo, send).trigger()).sent).toBe(2);
    expect(sizes).toEqual([2, 1, 1]);
  });

  it('telefon saati güvenilmezken ölçüm saati gönderilmez', async () => {
    const s = await setup();
    await add(s.repo);
    const engine = new SyncEngine({
      repo: s.repo,
      send: s.server.send,
      getSession: () => s.session.current,
      now: () => NOW,
      isClockUnreliable: () => true,
    });
    expect((await engine.trigger()).sent).toBe(1);
    expect(s.server.calls[0]!.items[0]!.measuredAt).toBeNull();
  });

  it('kodsuz 400/422 (proxy/captive portal) ret sayılmaz: satır bekler, işaret kalır, bölünmez, yeniden denenir', async () => {
    for (const status of [400, 422]) {
      const s = await setup();
      await add(s.repo);
      await add(s.repo, { householdId: 'h2' });
      s.server.mode = { status, codeless: true };
      const r = await s.engine.trigger();
      expect(r.auth).toBe(false);
      expect(r.problems).toBe(0);
      expect(r.server).toBe(true);
      expect(s.server.calls).toHaveLength(1); // bölme yok
      const rows = await s.repo.listQueue(USER_A);
      expect(rows.map((x) => [x.status, x.sendStarted, x.maybeWritten])).toEqual([
        ['pending', true, true],
        ['pending', true, true],
      ]);
      expect(s.timers).toHaveLength(1); // artan aralıkla yeniden denenir
    }
  });

  it('200 ama sözleşmeye uymayan gövde (HTML): çökmez, satırlar bekler, yeniden denenir', async () => {
    const s = await setup();
    await add(s.repo);
    s.server.mode = 'html200';
    const r = await s.engine.trigger();
    expect(r.server).toBe(true);
    expect(r.dbError).toBe(false);
    expect(await s.repo.listQueue(USER_A)).toMatchObject([
      { status: 'pending', sendStarted: true, lastErrorCode: 'bad_response' },
    ]);
    expect(s.timers).toHaveLength(1);
    s.server.mode = null;
    expect((await s.engine.trigger()).sent).toBe(1);
  });

  it('sonucu bilinmeyen satır: gerçek 400 tek başına kalsa da silinemez/değiştirilemez; sonra AlreadyExisted ile kapanır', async () => {
    const s = await setup();
    const a = await add(s.repo);
    s.server.mode = 'network-after'; // sunucu yazdı, yanıt kayboldu
    await s.engine.trigger();
    s.server.mode = { status: 400 }; // gerçek 400 (kodlu)
    await s.engine.trigger();
    const [row] = await s.repo.listQueue(USER_A);
    expect(row).toMatchObject({ status: 'problem', sendStarted: true, maybeWritten: true });
    expect(await s.repo.deleteUnsent(USER_A, a.clientId)).toBe(false);
    expect(
      await s.repo.updateUnsent(USER_A, a.clientId, {
        kg: '1',
        source: 'Manual',
        deviceReadingId: null,
        measuredAt: NOW.toISOString(),
      }),
    ).toBe(false);
    // "Tekrar gönder" işareti sıfırlamaz
    expect(await s.repo.retryProblem(USER_A, a.clientId)).toBe(true);
    expect(await s.repo.getQueueRow(USER_A, a.clientId)).toMatchObject({
      status: 'pending',
      sendStarted: true,
      maybeWritten: true,
    });
    expect(await s.repo.deleteUnsent(USER_A, a.clientId)).toBe(false);
    s.server.mode = null;
    const r = await s.engine.trigger();
    expect(r.sent).toBe(1);
    expect(s.server.records).toHaveLength(1);
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
  });

  it('bağlantı kesin yoksa istek denenmez ve satır işaretlenmez', async () => {
    const s = await setup();
    const a = await add(s.repo);
    const offline = { v: true };
    const engine = new SyncEngine({
      repo: s.repo,
      send: s.server.send,
      getSession: () => s.session.current,
      now: () => NOW,
      isOffline: () => offline.v,
      setTimer: () => null,
    });
    const r = await engine.trigger();
    expect(r.network).toBe(true);
    expect(s.server.calls).toHaveLength(0);
    expect(await s.repo.getQueueRow(USER_A, a.clientId)).toMatchObject({
      sendStarted: false,
      attempts: 0,
    });
    expect(await s.repo.deleteUnsent(USER_A, a.clientId)).toBe(true);
  });

  it('bir satırın yerel yazımı başarısız olsa da diğer sonuçlar kaybolmaz; başarısız satır sonra AlreadyExisted ile kapanır', async () => {
    const s = await setup();
    await add(s.repo);
    await add(s.repo, { householdId: 'h2' });
    sqliteFaults.failWrites = 1;
    sqliteFaults.match = /DELETE FROM queue/;
    const r = await s.engine.trigger();
    sqliteFaults.failWrites = 0;
    sqliteFaults.match = null;
    expect(r.dbError).toBe(true);
    expect(r.sent).toBe(1);
    expect(await s.repo.listQueue(USER_A)).toHaveLength(1);
    expect((await s.repo.getPackage(USER_A))?.records.filter((x) => x.recordedByMe)).toHaveLength(
      1,
    );
    expect((await s.engine.trigger()).sent).toBe(1);
    expect(s.server.records).toHaveLength(2); // çift kayıt yok
    expect(await s.repo.listQueue(USER_A)).toEqual([]);
  });
});
