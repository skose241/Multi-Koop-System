import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render } from '@testing-library/react-native';
import { useEffect } from 'react';
import { AuthProvider, useAuth, type AuthContextValue } from '../auth/AuthContext';

const holder: { current: AuthContextValue | null } = { current: null };

function Probe() {
  const value = useAuth();
  useEffect(() => {
    holder.current = value;
  });
  return null;
}

/** Güncel AuthContext değeri (Probe her çizimde günceller). */
export const auth = () => holder.current!;

export async function setupAuth() {
  holder.current = null;
  const queryClient = new QueryClient();
  await render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <Probe />
      </AuthProvider>
    </QueryClientProvider>,
  );
  await act(async () => {});
  return queryClient;
}

/** Dışarıdan çözülebilen söz (yanıtı elle geciktirmek için). */
export function deferred<T>() {
  let resolve!: (v: T) => void;
  const promise = new Promise<T>((r) => (resolve = r));
  return { promise, resolve };
}
