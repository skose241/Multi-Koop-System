import { useGetHealth } from '../../api/generated/endpoints/sistem/sistem';

/** Orval'ın ürettiği health hook'u; yanıttan yalnızca gövde (data) döner. */
export function useHealthStatus() {
  return useGetHealth({
    query: { retry: false, select: (res) => res.data },
  });
}
