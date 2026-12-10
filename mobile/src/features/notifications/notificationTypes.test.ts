import { isSecurityType, notificationTarget, notificationTypeLabel } from './notificationTypes';

describe('bildirim türleri', () => {
  const all = () => true;
  const none = () => false;
  it('bilinen türler etiket ve hedef verir', () => {
    expect(notificationTypeLabel('prices.changed')).toBe('Fiyat');
    expect(notificationTarget('prices.changed', none)?.screen).toBe('Prices');
    expect(notificationTarget('milk.recorded', all)?.screen).toBe('Milk');
    expect(notificationTarget('vet.reminder', all)).toMatchObject({
      screen: 'Animals',
      params: { tab: 'checks' },
    });
  });
  it('izin yoksa hedef yok', () => {
    expect(notificationTarget('milk.corrected', none)).toBeNull();
    expect(notificationTarget('vet.reminder', none)).toBeNull();
  });
  it('bilinmeyen tür bozulmaz: etiket ve hedef null', () => {
    expect(notificationTypeLabel('x.y')).toBeNull();
    expect(notificationTarget('x.y', all)).toBeNull();
  });
});

describe('güvenlik bildirimleri', () => {
  it('security.* "Güvenlik" etiketi alır, gezinme bağlantısı yoktur', () => {
    expect(isSecurityType('security.unknown_device_attempt')).toBe(true);
    expect(isSecurityType('milk.recorded')).toBe(false);
    expect(notificationTypeLabel('security.refresh_reuse')).toBe('Güvenlik');
    expect(notificationTarget('security.refresh_reuse', () => true)).toBeNull();
  });
});
