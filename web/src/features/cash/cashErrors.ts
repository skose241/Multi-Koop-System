import type { QueryClient } from '@tanstack/react-query';
import { ApiError } from '../../api/errors';
import { invalidateByPrefix } from '../../lib/queryHelpers';

const STALE_CASH_CODES = new Set([
  'cash_day_not_open',
  'cash_day_already_open',
  'cash_day_stale',
  'cash_insufficient',
]);

/** Kasa durumu sunucuyla ayrışmış olabilir (yanıt kaybı, başka kasiyer): bu hatalarda kasa verisi yenilenir. */
export function isCashStateError(error: unknown): boolean {
  return error instanceof ApiError && error.code !== undefined && STALE_CASH_CODES.has(error.code);
}

export function refreshCashOnError(client: QueryClient, error: unknown): void {
  if (isCashStateError(error)) void invalidateByPrefix(client, '/api/cash');
}
