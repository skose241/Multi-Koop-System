import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loggedOut, loginAs, meResponse, problem, tokens } from '../../test/session';

const T = { timeout: 10000 };
// Test girdileri sahte/uydurma değerlerdir.
const TC = '10000000146';
const PIN = '482915';

async function fillLogin(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('TC kimlik no', {}, T), TC);
  await user.type(screen.getByLabelText('PIN (6 haneli)'), PIN);
  await user.click(screen.getByRole('button', { name: 'Giriş yap' }));
}

describe('Giriş akışı', () => {
  it('oturum yoksa korumalı sayfadan girişe yönlendirir', async () => {
    loggedOut();
    renderApp('/haneler');
    expect(await screen.findByRole('button', { name: 'Giriş yap' }, T)).toBeInTheDocument();
  });

  it('başarılı girişte X-Auth-Mode: cookie gönderir, izinleri alır ve panele geçer', async () => {
    loggedOut();
    let authMode: string | null = null;
    let body: unknown;
    server.use(
      http.post(`${API_URL}/api/auth/login`, async ({ request }) => {
        authMode = request.headers.get('X-Auth-Mode');
        body = await request.json();
        return HttpResponse.json(tokens('yeni-token'));
      }),
      http.get(`${API_URL}/api/me`, ({ request }) => {
        expect(request.headers.get('Authorization')).toBe('Bearer yeni-token');
        return HttpResponse.json(meResponse([]));
      }),
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({ items: [], page: 1, pageSize: 5, totalCount: 0, unreadCount: 0 }),
      ),
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/giris');
    await fillLogin(user);
    expect(await screen.findByText('Kooperatif Yönetim Paneli', {}, T)).toBeInTheDocument();
    expect(authMode).toBe('cookie');
    expect(body).toEqual({ nationalId: TC, pin: PIN, deviceToken: null });
  });

  it("401 hatasında PIN'imi unuttum yönlendirmesi gösterir", async () => {
    loggedOut();
    server.use(http.post(`${API_URL}/api/auth/login`, () => problem(401, 'unauthorized')));
    const user = userEvent.setup();
    renderApp('/giris');
    await fillLogin(user);
    expect(await screen.findByText(/TC kimlik no veya PIN hatalı/, {}, T)).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: /PIN'imi unuttum/ }).length).toBeGreaterThan(0);
  });

  it('429 too_many_attempts hatasında kilit mesajı gösterir', async () => {
    loggedOut();
    server.use(http.post(`${API_URL}/api/auth/login`, () => problem(429, 'too_many_attempts')));
    const user = userEvent.setup();
    renderApp('/giris');
    await fillLogin(user);
    expect(await screen.findByText(/Çok fazla hatalı deneme/, {}, T)).toBeInTheDocument();
  });

  it('PIN alanına rakam dışı karakter yazılamaz ve 6 haneden kısa PIN gönderilmez', async () => {
    loggedOut();
    let called = false;
    server.use(
      http.post(`${API_URL}/api/auth/login`, () => {
        called = true;
        return problem(401, 'unauthorized');
      }),
    );
    const user = userEvent.setup();
    renderApp('/giris');
    await user.type(await screen.findByLabelText('TC kimlik no', {}, T), TC);
    await user.type(screen.getByLabelText('PIN (6 haneli)'), 'ab12');
    await user.click(screen.getByRole('button', { name: 'Giriş yap' }));
    expect(await screen.findByText(/PIN 6 haneli/, {}, T)).toBeInTheDocument();
    expect(called).toBe(false);
  });
});

describe("İlk giriş / PIN'imi unuttum (OTP)", () => {
  async function requestStep(user: ReturnType<typeof userEvent.setup>) {
    await user.type(await screen.findByLabelText('TC kimlik no', {}, T), TC);
    await user.type(screen.getByLabelText('Telefon'), '05550000000');
    await user.click(screen.getByRole('button', { name: 'Kod gönder' }));
  }

  it("nötr mesaj gösterir, kodu ve yeni PIN'i gönderip giriş yaptırır", async () => {
    loggedOut();
    let verifyBody: unknown;
    let verifyMode: string | null = null;
    server.use(
      http.post(`${API_URL}/api/auth/otp/request`, () =>
        HttpResponse.json({ message: 'ok', validMinutes: 5 }),
      ),
      http.post(`${API_URL}/api/auth/otp/verify`, async ({ request }) => {
        verifyBody = await request.json();
        verifyMode = request.headers.get('X-Auth-Mode');
        return HttpResponse.json(tokens('otp-token'));
      }),
      http.get(`${API_URL}/api/me`, () => HttpResponse.json(meResponse([]))),
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({ items: [], page: 1, pageSize: 5, totalCount: 0, unreadCount: 0 }),
      ),
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/giris/ilk-giris');
    await requestStep(user);
    expect(
      await screen.findByText(/Bilgileriniz kayıtlıysa telefonunuza SMS gönderildi/, {}, T),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText('SMS kodu'), '123456');
    await user.type(screen.getByLabelText('Yeni PIN (6 haneli)'), PIN);
    await user.type(screen.getByLabelText('Yeni PIN (tekrar)'), PIN);
    await user.click(screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }));
    expect(await screen.findByText('Kooperatif Yönetim Paneli', {}, T)).toBeInTheDocument();
    expect(verifyBody).toEqual({ nationalId: TC, code: '123456', newPin: PIN });
    expect(verifyMode).toBe('cookie');
  });

  async function toVerifyStep(user: ReturnType<typeof userEvent.setup>) {
    server.use(
      http.post(`${API_URL}/api/auth/otp/request`, () =>
        HttpResponse.json({ message: 'ok', validMinutes: 5 }),
      ),
    );
    renderApp('/giris/ilk-giris');
    await requestStep(user);
    await screen.findByLabelText('SMS kodu', {}, T);
    await user.type(screen.getByLabelText('SMS kodu'), '123456');
    await user.type(screen.getByLabelText('Yeni PIN (6 haneli)'), '111111');
    await user.type(screen.getByLabelText('Yeni PIN (tekrar)'), '111111');
    await user.click(screen.getByRole('button', { name: /PIN'i kaydet ve giriş yap/ }));
  }

  it('invalid_otp hatasında kod mesajı gösterir', async () => {
    loggedOut();
    server.use(http.post(`${API_URL}/api/auth/otp/verify`, () => problem(400, 'invalid_otp')));
    await toVerifyStep(userEvent.setup());
    expect(
      await screen.findByText(/Doğrulama kodu hatalı veya süresi dolmuş/, {}, T),
    ).toBeInTheDocument();
  });

  it('PIN kuralı ihlalinde sunucunun newPin mesajını gösterir', async () => {
    loggedOut();
    server.use(
      http.post(`${API_URL}/api/auth/otp/verify`, () =>
        problem(400, 'validation_failed', { errors: { newPin: ['PIN çok kolay tahmin edilir.'] } }),
      ),
    );
    await toVerifyStep(userEvent.setup());
    await waitFor(() =>
      expect(screen.getAllByText('PIN çok kolay tahmin edilir.').length).toBeGreaterThan(0),
    );
  });

  it('429 too_many_requests için bekleme mesajı gösterir', async () => {
    loggedOut();
    server.use(
      http.post(`${API_URL}/api/auth/otp/request`, () => problem(429, 'too_many_requests')),
    );
    const user = userEvent.setup();
    renderApp('/giris/ilk-giris');
    await requestStep(user);
    expect(await screen.findByText(/Çok fazla istek gönderildi/, {}, T)).toBeInTheDocument();
  });
});

describe('PIN değiştirme ve çıkış', () => {
  it('yanlış mevcut PIN: 400 validation_failed + errors.currentPin alanın altında gösterilir', async () => {
    loginAs([]);
    server.use(
      http.post(`${API_URL}/api/auth/change-pin`, () =>
        problem(400, 'validation_failed', { errors: { currentPin: ['Mevcut PIN hatalı.'] } }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/pin-degistir');
    await user.type(await screen.findByLabelText('Mevcut PIN', {}, T), '123456');
    await user.type(screen.getByLabelText('Yeni PIN'), PIN);
    await user.type(screen.getByLabelText('Yeni PIN (tekrar)'), PIN);
    await user.click(screen.getByRole('button', { name: /PIN'i değiştir/ }));
    await waitFor(() =>
      expect(screen.getAllByText('Mevcut PIN hatalı.').length).toBeGreaterThanOrEqual(2),
    );
    expect(screen.queryByText(/Bir veya daha fazla alan/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /PIN'i değiştir/ })).toBeInTheDocument();
  });

  it('oturum süresi dolmuşsa (401 + refresh 401) girişe döner', async () => {
    loginAs([]);
    server.use(http.post(`${API_URL}/api/auth/change-pin`, () => problem(401, 'unauthorized')));
    const user = userEvent.setup();
    renderApp('/pin-degistir');
    await user.type(await screen.findByLabelText('Mevcut PIN', {}, T), '123456');
    await user.type(screen.getByLabelText('Yeni PIN'), PIN);
    await user.type(screen.getByLabelText('Yeni PIN (tekrar)'), PIN);
    // Refresh artık geçersiz: oturum biter.
    server.use(http.post(`${API_URL}/api/auth/refresh`, () => problem(401, 'unauthorized')));
    await user.click(screen.getByRole('button', { name: /PIN'i değiştir/ }));
    expect(await screen.findByRole('button', { name: 'Giriş yap' }, T)).toBeInTheDocument();
  });

  it('çıkışta logout çağrılır ve giriş ekranına dönülür', async () => {
    loginAs([]);
    let logoutMode: string | null = null;
    server.use(
      http.post(`${API_URL}/api/auth/logout`, ({ request }) => {
        logoutMode = request.headers.get('X-Auth-Mode');
        return new HttpResponse(null, { status: 204 });
      }),
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: /Test Kullanıcı/ }, T));
    await user.click(await screen.findByText('Çıkış yap'));
    expect(await screen.findByRole('button', { name: 'Giriş yap' }, T)).toBeInTheDocument();
    expect(logoutMode).toBe('cookie');
  });
});

describe('Geçici hatalar oturumu bitirmez', () => {
  it('sayfa yenilemede refresh 503 verirse bağlantı sorunu gösterilir, tekrar dene çalışır', async () => {
    server.use(http.post(`${API_URL}/api/auth/refresh`, () => problem(503, 'internal_error')));
    const user = userEvent.setup();
    renderApp('/');
    expect(await screen.findByText('Bağlantı sorunu', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Giriş yap' })).not.toBeInTheDocument();
    server.use(
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
      ),
    );
    loginAs([]);
    await user.click(screen.getByRole('button', { name: 'Tekrar dene' }));
    expect(await screen.findByText('Kooperatif Yönetim Paneli', {}, T)).toBeInTheDocument();
  });

  it('sayfa yenilemede ağ hatasında da bağlantı sorunu gösterilir', async () => {
    server.use(http.post(`${API_URL}/api/auth/refresh`, () => HttpResponse.error()));
    renderApp('/');
    expect(await screen.findByText('Bağlantı sorunu', {}, T)).toBeInTheDocument();
  });

  it('çıkış sunucuya ulaşamazsa uyarı gösterilir ve oturum korunur', async () => {
    loginAs([]);
    server.use(
      http.post(`${API_URL}/api/auth/logout`, () => HttpResponse.error()),
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/');
    await user.click(await screen.findByRole('button', { name: /Test Kullanıcı/ }, T));
    await user.click(await screen.findByText('Çıkış yap'));
    expect(
      await screen.findByText('Çıkış sunucuda tamamlanamadı, tekrar deneyin.', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('Kooperatif Yönetim Paneli')).toBeInTheDocument();
  });

  it('pencere odağına dönülünce /api/me yeniden çekilir (izinler tazelenir)', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    try {
      loginAs([]);
      let meCalls = 0;
      server.use(
        http.get(`${API_URL}/api/me`, () => {
          meCalls++;
          return HttpResponse.json(meResponse([]));
        }),
        http.get(`${API_URL}/api/health`, () =>
          HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
        ),
      );
      renderApp('/');
      await screen.findByText('Kooperatif Yönetim Paneli', {}, T);
      expect(meCalls).toBe(1);
      vi.setSystemTime(Date.now() + 120_000);
      window.dispatchEvent(new Event('focus'));
      await waitFor(() => expect(meCalls).toBe(2));
    } finally {
      vi.useRealTimers();
    }
  });
});
