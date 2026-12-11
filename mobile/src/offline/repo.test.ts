import { sqliteFaults } from '../test/nodeSqlite';
import { USER_A, USER_B, makePackage, newRow, openTestRepo } from '../test/offlineHarness';
import { lastSyncKey } from './repo';
import type { PkgRecord } from './types';

afterEach(() => {
  sqliteFaults.failWrites = 0;
  sqliteFaults.match = null;
});

const rec = (over: Partial<PkgRecord> = {}): PkgRecord => ({
  id: 's1',
  clientId: null,
  householdId: 'h1',
  memberNo: '1001',
  displayName: 'Ali Yılmaz',
  collectionDate: '2026-12-10',
  session: 'Morning',
  kg: '10',
  recordedByMe: false,
  isOffRoute: false,
  isCorrected: false,
  canCorrect: false,
  ...over,
});

describe('kuyruk', () => {
  it('aynı kullanıcı + hane + gün + sağım için tek satır (çift dokunuş dahil); veritabanı seviyesinde', async () => {
    const { repo } = await openTestRepo();
    const [first, second] = await Promise.all([
      repo.insertQueue(newRow()),
      repo.insertQueue(newRow()),
    ]);
    expect([first.ok, second.ok].sort()).toEqual([false, true]);
    expect(await repo.listQueue(USER_A)).toHaveLength(1);
    // farklı sağım, gün, hane ya da kullanıcı serbest
    expect((await repo.insertQueue(newRow({ session: 'Evening' }))).ok).toBe(true);
    expect((await repo.insertQueue(newRow({ collectionDate: '2026-12-09' }))).ok).toBe(true);
    expect((await repo.insertQueue(newRow({ householdId: 'h2' }))).ok).toBe(true);
    expect((await repo.insertQueue(newRow({ userId: USER_B }))).ok).toBe(true);
  });

  it('başka kullanıcının satırı görünmez ve değiştirilemez/silinemez/gönderime alınamaz', async () => {
    const { repo } = await openTestRepo();
    const a = newRow();
    await repo.insertQueue(a);
    expect(await repo.listQueue(USER_B)).toEqual([]);
    expect(await repo.getQueueRow(USER_B, a.clientId)).toBeNull();
    expect(await repo.listSendable(USER_B)).toEqual([]);
    expect(await repo.markSending(USER_B, [a.clientId])).toEqual([]);
    expect(await repo.deleteUnsent(USER_B, a.clientId)).toBe(false);
    expect(
      await repo.updateUnsent(USER_B, a.clientId, {
        kg: '1',
        source: 'Manual',
        deviceReadingId: null,
        measuredAt: a.measuredAt,
      }),
    ).toBe(false);
    expect(await repo.countUnsent(USER_B)).toEqual({ pending: 0, problem: 0 });
    expect(await repo.countUnsent(USER_A)).toEqual({ pending: 1, problem: 0 });
    expect(await repo.countUnsent()).toEqual({ pending: 1, problem: 0 });
    const [row] = await repo.listQueue(USER_A);
    expect(row?.sendStarted).toBe(false); // B'nin markSending'i A'nın satırını işaretlemedi
  });

  it('değiştirme/silme gönderilmeye başlanmamış satırda mümkün; başlanmışta koşullu UPDATE 0 satır etkiler', async () => {
    const { repo } = await openTestRepo();
    const a = newRow();
    await repo.insertQueue(a);
    const v = {
      kg: '20',
      source: 'Manual' as const,
      deviceReadingId: null,
      measuredAt: a.measuredAt,
    };
    expect(await repo.updateUnsent(USER_A, a.clientId, v)).toBe(true);
    expect((await repo.getQueueRow(USER_A, a.clientId))?.kg).toBe('20');

    const [marked] = await repo.markSending(USER_A, [a.clientId]);
    expect(marked).toMatchObject({ kg: '20', sendStarted: true, attempts: 1 });
    expect(await repo.updateUnsent(USER_A, a.clientId, { ...v, kg: '30' })).toBe(false);
    expect(await repo.deleteUnsent(USER_A, a.clientId)).toBe(false);
    expect((await repo.getQueueRow(USER_A, a.clientId))?.kg).toBe('20');
  });

  it('düzenleme ile gönderime başlama yarışı: kazanan ne olursa olsun gönderilen değer = saklanan değer', async () => {
    for (let n = 0; n < 20; n++) {
      const { repo } = await openTestRepo();
      const a = newRow();
      await repo.insertQueue(a);
      const v = {
        kg: '99',
        source: 'Manual' as const,
        deviceReadingId: null,
        measuredAt: a.measuredAt,
      };
      const [edited, sent] = await Promise.all([
        repo.updateUnsent(USER_A, a.clientId, v),
        repo.markSending(USER_A, [a.clientId]),
      ]);
      const stored = await repo.getQueueRow(USER_A, a.clientId);
      expect(sent[0]?.kg).toBe(stored?.kg); // gönderilecek değer her zaman veritabanındakiyle aynı
      expect(stored?.kg).toBe(edited ? '99' : '12.5');
    }
  });

  it('yazma hatasında kayıt eklenmez ve hata fırlatılır (arayüz kullanıcıya söyler)', async () => {
    const { repo } = await openTestRepo();
    sqliteFaults.failWrites = 1;
    await expect(repo.insertQueue(newRow())).rejects.toThrow('disk I/O');
    expect(await repo.listQueue(USER_A)).toEqual([]);
    expect((await repo.insertQueue(newRow())).ok).toBe(true);
  });

  it('yeniden başlatma: kuyruk aynen durur', async () => {
    const t = await openTestRepo();
    const a = newRow();
    await t.repo.insertQueue(a);
    await t.repo.markSending(USER_A, [a.clientId]);
    const again = await t.reopen();
    expect(await again.listQueue(USER_A)).toMatchObject([
      { clientId: a.clientId, kg: '12.5', sendStarted: true, status: 'pending' },
    ]);
  });

  it('sorunlu satır: "Anladım" siler; "Tekrar gönder" çakışmada yok, bilinmeyende var', async () => {
    const { repo } = await openTestRepo();
    const a = newRow();
    const b = newRow({ householdId: 'h2' });
    await repo.insertQueue(a);
    await repo.insertQueue(b);
    await repo.resolveError(USER_A, a.clientId, { kind: 'unknown', code: 'x', message: 'm' });
    await repo.resolveConflict(
      USER_A,
      b.clientId,
      { id: 's', kg: '5', recordedByMe: false },
      null,
      'm',
    );
    expect(await repo.retryProblem(USER_A, b.clientId)).toBe(false);
    expect(await repo.retryProblem(USER_A, a.clientId)).toBe(true);
    expect((await repo.getQueueRow(USER_A, a.clientId))?.status).toBe('pending');
    expect(await repo.dismissProblem(USER_A, a.clientId)).toBe(false); // artık sorunlu değil
    expect(await repo.dismissProblem(USER_A, b.clientId)).toBe(true);
    expect(await repo.getQueueRow(USER_A, b.clientId)).toBeNull();
  });
});

describe('paket ve profil', () => {
  it('yeni paket eskisinin yerine geçer; kullanıcıya özeldir', async () => {
    const { repo } = await openTestRepo();
    await repo.savePackage(USER_A, makePackage());
    await repo.savePackage(USER_A, makePackage({ maxKg: '500', records: [rec()] }));
    const p = await repo.getPackage(USER_A);
    expect(p?.maxKg).toBe('500');
    expect(p?.records).toHaveLength(1);
    expect(await repo.getPackage(USER_B)).toBeNull();
    // başka kullanıcının paketi kaydedilince öncekinin hane listesi telefonda kalmaz
    await repo.savePackage(USER_B, makePackage());
    expect(await repo.getPackage(USER_A)).toBeNull();
    expect(await repo.getPackage(USER_B)).not.toBeNull();
  });

  it('paket yazımı yarıda kesilirse eski paket korunur (tek transaction)', async () => {
    const { repo } = await openTestRepo();
    await repo.savePackage(USER_A, makePackage({ maxKg: '111' }));
    sqliteFaults.failWrites = 1;
    sqliteFaults.match = /INSERT OR REPLACE INTO package/;
    await expect(repo.savePackage(USER_A, makePackage({ maxKg: '222' }))).rejects.toThrow();
    expect((await repo.getPackage(USER_A))?.maxKg).toBe('111');
  });

  it('çıkışta paket ve profil silinir, GÖNDERİLMEMİŞ KAYITLAR kalır', async () => {
    const { repo } = await openTestRepo();
    await repo.saveProfile(USER_A, 'Ali', 't');
    await repo.savePackage(USER_A, makePackage());
    await repo.insertQueue(newRow());
    await repo.clearSessionData();
    expect(await repo.getProfile()).toBeNull();
    expect(await repo.getPackage(USER_A)).toBeNull();
    expect(await repo.listQueue(USER_A)).toHaveLength(1);
  });

  it('başka kullanıcı profil yazınca önceki profil ve paket gider, kuyruk kalır', async () => {
    const { repo } = await openTestRepo();
    await repo.saveProfile(USER_A, 'Ali', 't');
    await repo.savePackage(USER_A, makePackage());
    await repo.insertQueue(newRow());
    await repo.saveProfile(USER_B, 'Veli', 't');
    expect(await repo.getProfile()).toEqual({ userId: USER_B, fullName: 'Veli' });
    expect(await repo.getPackage(USER_A)).toBeNull();
    expect(await repo.listQueue(USER_A)).toHaveLength(1);
    expect(await repo.listQueue(USER_B)).toHaveLength(0);
  });

  it('sunucu kaydı yerel görünüme işlenir; aynı hane/gün/sağım tek kalır', async () => {
    const { repo } = await openTestRepo();
    await repo.savePackage(USER_A, makePackage({ records: [rec({ id: 'old', kg: '5' })] }));
    await repo.upsertRecord(USER_A, rec({ id: 'new', kg: '6', recordedByMe: true }));
    const p = await repo.getPackage(USER_A);
    expect(p?.records.map((r) => [r.id, r.kg])).toEqual([['new', '6']]);
    await repo.setMeta(lastSyncKey(USER_A), 'x');
    expect(await repo.getMeta(lastSyncKey(USER_A))).toBe('x');
  });

  it('hiçbir tabloda TC, telefon, PIN ya da belirteç sütunu yok', async () => {
    const { raw } = await openTestRepo();
    const cols = raw
      .prepare(
        "SELECT m.name AS t, p.name AS c FROM sqlite_master m, pragma_table_info(m.name) p WHERE m.type = 'table'",
      )
      .all() as { t: string; c: string }[];
    expect(
      cols.filter((c) => /national|tc_?no|phone|pin|token|password|secret/i.test(c.c)),
    ).toEqual([]);
  });

  it.each([
    ['internal_error', 'transient', false],
    ['bad_request', 'permanent', false],
    ['garip_kod', 'unknown', false],
    ['price_not_defined', 'transient', true],
  ] as const)(
    'sonucu bilinmeyen satır %s alınca koruma yalnızca kod "yazılmadı"yı kanıtlıyorsa kalkar',
    async (code, kind, released) => {
      const { repo } = await openTestRepo();
      const row = newRow();
      await repo.insertQueue(row);
      await repo.markSending(USER_A, [row.clientId]);
      await repo.noteFailure(USER_A, [row.clientId], { code: 'network', message: null }); // yanıt kayboldu
      await repo.markSending(USER_A, [row.clientId]);
      await repo.resolveError(USER_A, row.clientId, { kind, code, message: 'x' });
      expect((await repo.getQueueRow(USER_A, row.clientId))?.maybeWritten).toBe(!released);
      await repo.retryProblem(USER_A, row.clientId);
      expect(await repo.deleteUnsent(USER_A, row.clientId)).toBe(released);
    },
  );

  it('tekillik dışındaki kısıt hatası "zaten var" diye gizlenmez', async () => {
    const { repo } = await openTestRepo();
    await expect(repo.insertQueue(newRow({ session: 'Noon' as never }))).rejects.toThrow();
    expect(await repo.listQueue(USER_A)).toEqual([]);
  });
});
