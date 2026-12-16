import {
  isAdvanceType,
  isSecurityType,
  notificationTarget,
  notificationTypeLabel,
} from './notificationTypes';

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

describe('avans bildirimleri', () => {
  it.each(['advance.approved', 'advance.rejected', 'advance.expired', 'advance.cancelled'])(
    '%s Taleplerim ekranına gider (bildirim talep kimliği taşımaz, parametre yok)',
    (type) => {
      expect(isAdvanceType(type)).toBe(true);
      expect(notificationTypeLabel(type)).not.toBeNull();
      const target = notificationTarget(type, (p) => p === 'Advance.Request.Own');
      expect(target?.screen).toBe('MyAdvances');
      expect(target?.params).toBeUndefined();
    },
  );
  it('avans izni yoksa hedef yok; avans olmayan tür avans sayılmaz', () => {
    expect(notificationTarget('advance.approved', () => false)).toBeNull();
    expect(isAdvanceType('milk.recorded')).toBe(false);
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
