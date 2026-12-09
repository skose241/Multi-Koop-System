import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { T, VET_PERMS, detail, mockAnimals, mockPriceItems, paged } from './testData';

const delay = () => new Promise((r) => setTimeout(r, 300));

describe('Pencerelerde çift tıklama tek istek gönderir', () => {
  it('gerekçe penceresi (işlem iptali)', async () => {
    loginAs(VET_PERMS);
    server.use(http.get(`${API_URL}/api/vet/records/r-1`, () => HttpResponse.json(detail())));
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/vet/records/r-1/cancel`, async () => {
        posts++;
        await delay();
        return HttpResponse.json(detail());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/r-1');
    await user.click(await screen.findByRole('button', { name: 'İşlemi iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış müşteri');
    await user.dblClick(within(dialog).getByRole('button', { name: /İşlemi iptal et/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });

  it('düzeltme penceresi', async () => {
    loginAs(VET_PERMS);
    mockPriceItems();
    mockAnimals();
    server.use(http.get(`${API_URL}/api/vet/records/r-1`, () => HttpResponse.json(detail())));
    let puts = 0;
    server.use(
      http.put(`${API_URL}/api/vet/records/r-1`, async () => {
        puts++;
        await delay();
        return HttpResponse.json(detail());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/r-1');
    await user.click(await screen.findByRole('button', { name: 'Düzelt' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Düzeltme gerekçesi'), 'Açıklama düzeltildi');
    await user.dblClick(within(dialog).getByRole('button', { name: /Düzeltmeyi kaydet/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(puts).toBe(1);
  });

  it('müşteri penceresi', async () => {
    loginAs(VET_PERMS);
    server.use(http.get(`${API_URL}/api/vet/customers`, () => HttpResponse.json(paged([]))));
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/vet/customers`, async () => {
        posts++;
        await delay();
        return HttpResponse.json(
          {
            id: 'c-1',
            name: 'Mehmet',
            phone: '+905551234567',
            phoneIsMasked: false,
            village: null,
            note: null,
            isActive: true,
            createdAt: '2026-12-09T00:00:00Z',
          },
          { status: 201 },
        );
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/musteriler');
    await user.click(await screen.findByRole('button', { name: /Yeni müşteri/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Ad soyad'), 'Mehmet');
    await user.type(within(dialog).getByLabelText('Telefon'), '5551234567');
    await user.dblClick(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });
});
