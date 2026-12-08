import type { PeriodDto } from '../api/generated/model';
import { formatDate } from './format';

export function periodLabel(period: Pick<PeriodDto, 'startDate' | 'endDate'>): string {
  return `${formatDate(period.startDate)} - ${formatDate(period.endDate)}`;
}
