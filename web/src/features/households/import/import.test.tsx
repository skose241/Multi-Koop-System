import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../../test/renderApp';
import { API_URL, server } from '../../../test/server';
import { loginAs } from '../../../test/session';

const T = { timeout: 10000 };
const HASH = 'a'.repeat(64);

const row = (n: number, extra: Record<string, unknown> = {}) => ({
  rowNumber: n,
  memberNo: `10${n}`,
  fullName: `Üye ${n}`,
  maskedNationalId: '100******46',
  action: 'Add',
  errors: [],
  warnings: [],
  ...extra,
});

function upload(user: ReturnType<typeof userEvent.setup>) {
  const input = document.querySelector('input[type="file"]') as HTMLInputElement;
  const file = new File(['x'], 'uyeler.xlsx', {
    type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
  });
  return user.upload(input, file);
}

describe('Excel üye içe aktarma', () => {
  it('izni yoksa sayfa açılmaz', async () => {
    loginAs(['Households.View']);
    renderApp('/haneler/ice-aktar');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('önizlemede hatalı satırlar gösterilir ve "Uygula" kapalı kalır', async () => {
    loginAs(['Households.Import']);
    let applied = false;
    server.use(
      http.post(`${API_URL}/api/households/import/preview`, () =>
        HttpResponse.json({
          addCount: 1,
          updateCount: 0,
          unchangedCount: 0,
          errorCount: 1,
          canApply: false,
          fileSha256: HASH,
          rows: [row(2), row(3, { action: 'Error', errors: ['TC kimlik no geçersiz.'] })],
        }),
      ),
      http.post(`${API_URL}/api/households/import/apply`, () => {
        applied = true;
        return HttpResponse.json({ addedCount: 1, updatedCount: 0, unchangedCount: 0 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler/ice-aktar');
    await screen.findByText(/Excel dosyasını buraya/, {}, T);
    await upload(user);
    expect(await screen.findByText('TC kimlik no geçersiz.', {}, T)).toBeInTheDocument();
    expect(
      screen.getByText(
        'Hatalı satırlar var; aktarım yapılamaz. Dosyayı düzeltip yeniden yükleyin.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Uygula' })).toBeDisabled();
    expect(applied).toBe(false);
  });

  it('uyarılı ama hatasız önizlemede uygulanır ve sonuç özeti gösterilir', async () => {
    loginAs(['Households.Import']);
    // İstemci, önizlemedeki özeti form alanı olarak ekler (jsdom'da istek gövdesi okunamadığı için FormData izlenir).
    const appended: Record<string, unknown> = {};
    const spy = vi.spyOn(FormData.prototype, 'append').mockImplementation(function (
      this: FormData,
      name: string,
      value: unknown,
    ) {
      appended[name] = value;
    });
    server.use(
      http.post(`${API_URL}/api/households/import/preview`, () =>
        HttpResponse.json({
          addCount: 2,
          updateCount: 0,
          unchangedCount: 0,
          errorCount: 0,
          canApply: true,
          fileSha256: HASH,
          rows: [row(2, { warnings: ['Telefon biçimi düzeltildi.'] }), row(3)],
        }),
      ),
      http.post(`${API_URL}/api/households/import/apply`, () =>
        HttpResponse.json({ addedCount: 2, updatedCount: 0, unchangedCount: 0 }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/haneler/ice-aktar');
    await screen.findByText(/Excel dosyasını buraya/, {}, T);
    await upload(user);
    expect(await screen.findByText('Telefon biçimi düzeltildi.', {}, T)).toBeInTheDocument();
    const apply = screen.getByRole('button', { name: 'Uygula' });
    await waitFor(() => expect(apply).toBeEnabled());
    await user.click(apply);
    expect(await screen.findByText('İçe aktarma tamamlandı', {}, T)).toBeInTheDocument();
    expect(screen.getByText(/2 hane eklendi/)).toBeInTheDocument();
    // önizlemedeki dosya özeti uygulamada geri gönderilir
    expect(appended.expectedSha256).toBe(HASH);
    spy.mockRestore();
  });

  it('uygulamada dosya farklıysa (409) hata gösterilir ve sonuç ekranına geçilmez', async () => {
    loginAs(['Households.Import']);
    server.use(
      http.post(`${API_URL}/api/households/import/preview`, () =>
        HttpResponse.json({
          addCount: 1,
          updateCount: 0,
          unchangedCount: 0,
          errorCount: 0,
          canApply: true,
          fileSha256: HASH,
          rows: [row(2)],
        }),
      ),
      http.post(`${API_URL}/api/households/import/apply`, () =>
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
    renderApp('/haneler/ice-aktar');
    await screen.findByText(/Excel dosyasını buraya/, {}, T);
    await upload(user);
    const apply = await screen.findByRole('button', { name: 'Uygula' }, T);
    await waitFor(() => expect(apply).toBeEnabled());
    await user.click(apply);
    expect(
      await screen.findByText(/önizlemede incelenen dosyadan farklı/, {}, T),
    ).toBeInTheDocument();
    expect(screen.queryByText('İçe aktarma tamamlandı')).not.toBeInTheDocument();
  });
});
