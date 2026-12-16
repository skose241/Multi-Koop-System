import { screen } from '@testing-library/react-native';
import { json } from '../../test/fetchMock';
import { freezeDate, SCREEN_MARK, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import { advance, milkReport, notification, notifications, paged } from '../../test/fixtures';
import { press } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

describe('Bildirimler', () => {
  it('liste, tek tek okundu işaretleme, listeyi yenileme', async () => {
    let read = false;
    const api = await renderFarmerApp({
      'GET /api/notifications': () =>
        json(200, notifications([notification({ isRead: read })], read ? 0 : 1)),
      'POST /api/notifications/n1/read': () => {
        read = true;
        return json(200, { updated: 1 });
      },
    });
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    expect(await screen.findByText('1 okunmamış bildirim')).toBeTruthy();
    expect(screen.getByText('Sabah sütünüz kaydedildi.')).toBeTruthy();
    await press('Okundu işaretle');
    expect(await screen.findByText('Okunmamış bildirim yok')).toBeTruthy();
    expect(api.count('POST /api/notifications/n1/read')).toBe(1);
  });

  it('tümünü okundu işaretle', async () => {
    let read = false;
    const api = await renderFarmerApp({
      'GET /api/notifications': () =>
        json(
          200,
          notifications(
            [notification({ isRead: read }), notification({ id: 'n2', isRead: read })],
            read ? 0 : 2,
          ),
        ),
      'POST /api/notifications/read-all': () => {
        read = true;
        return json(200, { updated: 2 });
      },
    });
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    await screen.findByText('2 okunmamış bildirim');
    await press('Tümünü okundu işaretle');
    expect(await screen.findByText('Okunmamış bildirim yok')).toBeTruthy();
    expect(api.count('POST /api/notifications/read-all')).toBe(1);
  });

  it('tür bilinmiyorsa düz gösterilir (bağlantı/etiket yok, ekran bozulmaz)', async () => {
    await renderFarmerApp({
      'GET /api/notifications': () =>
        json(
          200,
          notifications([notification({ type: 'yeni.bilinmeyen', title: 'Garip', body: 'Metin' })]),
        ),
    });
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    expect(await screen.findByText('Garip')).toBeTruthy();
    expect(screen.getByText('Metin')).toBeTruthy();
    expect(screen.queryByText(/›$/)).toBeNull();
  });

  it('süt bildirimine dokununca süt ekranı açılır; izin yoksa bağlantı yoktur', async () => {
    const routes = {
      'GET /api/notifications': () => json(200, notifications([notification()])),
      'GET /api/milk/households/h1/report': () => json(200, milkReport([])),
    };
    await renderFarmerApp(routes);
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    await press(/Süt kaydı girildi/);
    expect(await screen.findByText('Aralık 2026')).toBeTruthy();
  });

  it('avans bildirimine dokununca Taleplerim açılır ve talep sunucudan TAZE okunur', async () => {
    let status = 'Requested';
    const api = await renderFarmerApp(
      {
        'GET /api/notifications': () =>
          json(
            200,
            notifications([
              notification({
                id: 'n7',
                type: 'advance.approved',
                title: 'Avans onaylandı',
                body: 'Avansınız onaylandı.',
              }),
            ]),
          ),
        'GET /api/advance/requests': () =>
          json(200, paged([advance({ status, canCancel: status === 'Requested' })])),
      },
      { permissions: ['Advance.Request.Own'] },
    );
    // Ana sayfa kartı talebi "Onay bekliyor" diye önbelleğe alır.
    expect(await screen.findByText('Onay bekliyor')).toBeTruthy();
    status = 'Approved';
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    await screen.findByText('Avansınız onaylandı.');
    await press(/Avans onaylandı\. Avansınız onaylandı\./);
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
    // Eski durum değil, sunucudaki güncel durum.
    expect(await screen.findByText('Onaylandı')).toBeTruthy();
    expect(screen.queryByText('Onay bekliyor')).toBeNull();
    expect(api.count('GET /api/advance/requests')).toBeGreaterThan(1);
  });

  it('izinsiz kullanıcıda süt bildiriminde "git" bağlantısı görünmez', async () => {
    await renderFarmerApp(
      { 'GET /api/notifications': () => json(200, notifications([notification()])) },
      { permissions: [] },
    );
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    expect(await screen.findByText('Süt kaydı girildi')).toBeTruthy();
    expect(screen.queryByText('Süt ekranına git ›')).toBeNull();
  });
});
