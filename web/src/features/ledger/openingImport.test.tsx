import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };
const HASH = 'b'.repeat(64);

const row = (n: number, extra: Record<string, unknown> = {}) => ({
  rowNumber: n,
  memberNo: `10${n}`,
  householdName: `Hane ${n}`,
  action: 'Add',
  direction: 'Debit',
  amount: '250.00',
  errors: [],
  warnings: [],
  ...extra,
});

const preview = (extra: Record<string, unknown> = {}) => ({
  addCount: 2,
  skipCount: 0,
  errorCount: 0,
  totalDebit: '250.00',
  totalCredit: '75.50',
  canApply: true,
  fileSha256: HASH,
  rows: [row(2), row(3, { direction: 'Credit', amount: '75.50' })],
  ...extra,
});

function upload(user: ReturnType<typeof userEvent.setup>) {
  const input = document.querySelector('input[type="file"]') as HTMLInputElement;
  return user.upload(input, new File(['x'], 'acilis.xlsx'));
}

describe('Açılış bakiyesi içe aktarma', () => {
  it('izni yoksa sayfa açılmaz', async () => {
    loginAs(['Ledger.View']);
    renderApp('/cari-hesap/acilis-bakiyesi');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('pozitif = borç bilgisi yazar; önizleme borç/alacak ayırır; uygulamada expectedSha256 gönderilir', async () => {
    loginAs(['Ledger.OpeningBalance.Import']);
    const appended: Record<string, unknown> = {};
    const spy = vi.spyOn(FormData.prototype, 'append').mockImplementation(function (
      this: FormData,
      name: string,
      value: unknown,
    ) {
      appended[name] = value;
    });
    server.use(
      http.post(`${API_URL}/api/ledger/opening-balances/import/preview`, () =>
        HttpResponse.json(preview()),
      ),
      http.post(`${API_URL}/api/ledger/opening-balances/import/apply`, () =>
        HttpResponse.json({
          addedCount: 2,
          skippedCount: 0,
          totalDebit: '250.00',
          totalCredit: '75.50',
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap/acilis-bakiyesi');
    expect(
      await screen.findByText(
        'Pozitif tutar = hanenin borcu, negatif tutar = hanenin alacağı.',
        {},
        T,
      ),
    ).toBeInTheDocument();
    await upload(user);
    expect(await screen.findByText('Hane 2', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('Borç').length).toBeGreaterThan(0);
    expect(screen.getByText('75,50 TL', { selector: 'td span' })).toBeInTheDocument();
    const apply = screen.getByRole('button', { name: 'Uygula' });
    await waitFor(() => expect(apply).toBeEnabled());
    await user.click(apply);
    expect(await screen.findByText('Açılış bakiyeleri aktarıldı', {}, T)).toBeInTheDocument();
    expect(appended.expectedSha256).toBe(HASH);
    spy.mockRestore();
  });

  it('hatalı satır varsa "Uygula" kapalıdır', async () => {
    loginAs(['Ledger.OpeningBalance.Import']);
    server.use(
      http.post(`${API_URL}/api/ledger/opening-balances/import/preview`, () =>
        HttpResponse.json(
          preview({
            canApply: false,
            errorCount: 1,
            rows: [row(2, { action: 'Error', direction: null, errors: ['Üye kodu bulunamadı.'] })],
          }),
        ),
      ),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap/acilis-bakiyesi');
    await screen.findByText(/Excel dosyasını buraya/, {}, T);
    await upload(user);
    expect(await screen.findByText('Üye kodu bulunamadı.', {}, T)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Uygula' })).toBeDisabled();
  });

  it('dosya farklıysa (409) hata gösterilir', async () => {
    loginAs(['Ledger.OpeningBalance.Import']);
    server.use(
      http.post(`${API_URL}/api/ledger/opening-balances/import/preview`, () =>
        HttpResponse.json(preview()),
      ),
      http.post(`${API_URL}/api/ledger/opening-balances/import/apply`, () =>
        HttpResponse.json(
          {
            title: 'Çakışma',
            status: 409,
            code: 'conflict',
            detail: 'Gönderilen dosya, önizlemede incelenen dosyadan farklı.',
          },
          { status: 409 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap/acilis-bakiyesi');
    await screen.findByText(/Excel dosyasını buraya/, {}, T);
    await upload(user);
    const apply = await screen.findByRole('button', { name: 'Uygula' }, T);
    await waitFor(() => expect(apply).toBeEnabled());
    await user.click(apply);
    expect(
      await screen.findByText(/önizlemede incelenen dosyadan farklı/, {}, T),
    ).toBeInTheDocument();
    expect(screen.queryByText('Açılış bakiyeleri aktarıldı')).not.toBeInTheDocument();
  });
});
