import { sessionEpoch } from '../api/session';
import { pendingIds } from './pendingIds';

beforeEach(() => pendingIds.clear());

it('aynı veri için aynı kimlik; silinince, başka kullanıcıda ve başka veride yeni kimlik', () => {
  const id = pendingIds.getOrCreate('u1', 's', 'a');
  expect(pendingIds.getOrCreate('u1', 's', 'a')).toBe(id);
  expect(pendingIds.getOrCreate('u2', 's', 'a')).not.toBe(id);
  expect(pendingIds.getOrCreate('u1', 's', 'b')).not.toBe(id);
  pendingIds.delete('u1', 's', 'a');
  expect(pendingIds.getOrCreate('u1', 's', 'a')).not.toBe(id);
});

it('oturum değişince (çıkış/giriş) eski kimlik kullanılmaz', () => {
  const id = pendingIds.getOrCreate('u1', 's', 'a');
  sessionEpoch.bump();
  expect(pendingIds.getOrCreate('u1', 's', 'a')).not.toBe(id);
});
