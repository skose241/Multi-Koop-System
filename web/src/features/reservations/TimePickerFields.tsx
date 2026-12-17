import { DatePicker, Select, Space } from 'antd';
import dayjs from 'dayjs';
import { useTurkeyToday } from './useTurkeyToday';
import { HALF_HOUR_TIMES, durationOptions } from './time';

/** Türkiye takvim günü + yarım saat adımlı saat (+ isteğe bağlı süre). Tarayıcı saat dilimine bağlı değildir. */
export function TimePickerFields({
  date,
  time,
  minutes,
  onChange,
  allowPast = false,
  labelPrefix = '',
  durationMin,
  durationMax,
}: {
  date: string;
  time: string;
  minutes?: number;
  onChange: (next: { date: string; time: string; minutes: number }) => void;
  allowPast?: boolean;
  labelPrefix?: string;
  durationMin?: number;
  durationMax?: number;
}) {
  const today = useTurkeyToday();
  const emit = (p: Partial<{ date: string; time: string; minutes: number }>) =>
    onChange({ date, time, minutes: minutes ?? 0, ...p });
  return (
    <Space wrap>
      <DatePicker
        aria-label={`${labelPrefix}Tarih`}
        format="DD.MM.YYYY"
        allowClear={false}
        value={date ? dayjs(date) : null}
        disabledDate={(d) => !allowPast && d.format('YYYY-MM-DD') < today}
        onChange={(d) => d && emit({ date: d.format('YYYY-MM-DD') })}
      />
      <Select
        aria-label={`${labelPrefix}Başlangıç saati`}
        style={{ width: 100 }}
        value={time || undefined}
        placeholder="Saat"
        options={HALF_HOUR_TIMES.map((t) => ({ value: t, label: t }))}
        onChange={(t: string) => emit({ time: t })}
      />
      {minutes !== undefined && (
        <Select
          aria-label={`${labelPrefix}Süre`}
          style={{ width: 130 }}
          value={minutes || undefined}
          placeholder="Süre"
          options={durationOptions(durationMin, durationMax)}
          onChange={(m: number) => emit({ minutes: m })}
        />
      )}
    </Space>
  );
}
