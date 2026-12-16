import type { ListAdvanceRequestsParams } from '../../api/generated/model';

/** Hanenin açık (beklemede ya da onaylı) talebi; ana sayfa kartı ve talep ekranı aynı sorguyu paylaşır. */
export function openAdvanceParams(householdId: string): ListAdvanceRequestsParams {
  return { householdId, openOnly: true, page: 1, pageSize: 1 };
}

/** Kasa/avans/cari: bir avans işleminden sonra tazelenecek önbellek önekleri. */
export const ADVANCE_PREFIX = '/api/advance';
export const CASH_PREFIX = '/api/cash';
export const LEDGER_PREFIX = '/api/ledger';
export const SHOP_PREFIX = '/api/shop';
