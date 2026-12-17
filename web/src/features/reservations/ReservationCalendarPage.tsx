import { LeftOutlined, PlusOutlined, RightOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Radio, Select, Space } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import {
  useGetReservationCalendar,
  useListReservationResources,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ResourceKind } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { useReservationAccess } from './access';
import { CreateReservationModal, type NewReservationInitial } from './CreateReservationModal';
import { KIND_OPTIONS } from './labels';
import { PoolsAlert } from './PoolsAlert';
import { Timeline, type TimelineRow } from './Timeline';
import { addDays, dayBounds, dayLabel, startOfWeek } from './time';
import { useTurkeyToday } from './useTurkeyToday';

type View = 'day' | 'week';

/**
 * Takvim: gün görünümünde kaynak başına, hafta görünümünde seçilen kaynağın günlük dolu/boş saatleri.
 * Gün seçilmemişse "bugün"ü izler (sayfa gece yarısından sonra açık kalırsa bayatlamaz).
 */
export default function ReservationCalendarPage() {
  const access = useReservationAccess();
  const today = useTurkeyToday();
  const [view, setView] = useState<View>('day');
  const [picked, setPicked] = useState<string | null>(null);
  const [kind, setKind] = useState<ResourceKind | undefined>(undefined);
  const [weekResource, setWeekResource] = useState<string | undefined>(undefined);
  const [booking, setBooking] = useState<NewReservationInitial | null>(null);
  const submit = useRequestSubmit();

  const day = picked ?? today;
  const resources = useListReservationResources(kind ? { kind } : undefined);
  const active = (resources.data?.data ?? []).filter((x) => x.isActive);
  const effectiveWeekResource = weekResource ?? active[0]?.id;
  const monday = startOfWeek(day);

  const window = view === 'day' ? dayBounds(day, 1) : dayBounds(monday, 7);
  const enabled = view === 'day' || effectiveWeekResource !== undefined;
  const calendar = useGetReservationCalendar(
    {
      ...window,
      ...(view === 'day' && kind ? { kind } : {}),
      ...(view === 'week' && effectiveWeekResource ? { resourceId: effectiveWeekResource } : {}),
    },
    { query: { enabled: enabled && !resources.isPending } },
  );
  const items = calendar.data?.data ?? [];

  const rows: TimelineRow[] =
    view === 'day'
      ? active.map((x) => ({
          key: x.id,
          label: x.name,
          sub: x.kind === 'Well' ? (x.poolName ?? 'Kuyu') : 'Makine',
          resourceId: x.id,
          items: items.filter((i) => i.resourceId === x.id),
          bookable: access.canRequest(x.kind),
        }))
      : (() => {
          const res = active.find((x) => x.id === effectiveWeekResource);
          return Array.from({ length: 7 }, (_, i) => {
            const d = addDays(monday, i);
            return {
              key: d,
              label: dayLabel(d),
              day: d,
              resourceId: effectiveWeekResource ?? '',
              items,
              bookable: res ? access.canRequest(res.kind) : false,
            };
          });
        })();

  const step = view === 'day' ? 1 : 7;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <PoolsAlert />
      <Card
        title="Rezervasyon takvimi"
        extra={
          access.canRequestAny && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => setBooking({ date: day < today ? today : day })}
            >
              Çiftçi adına talep aç
            </Button>
          )
        }
      >
        <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
          <Space wrap>
            <Radio.Group
              value={view}
              optionType="button"
              aria-label="Görünüm"
              options={[
                { value: 'day', label: 'Gün' },
                { value: 'week', label: 'Hafta' },
              ]}
              onChange={(e) => setView(e.target.value as View)}
            />
            <Button
              aria-label="Önceki"
              icon={<LeftOutlined />}
              onClick={() => setPicked(addDays(day, -step))}
            />
            <DatePicker
              aria-label="Gün"
              format="DD.MM.YYYY"
              allowClear={false}
              value={dayjs(day)}
              onChange={(d) => d && setPicked(d.format('YYYY-MM-DD'))}
            />
            <Button
              aria-label="Sonraki"
              icon={<RightOutlined />}
              onClick={() => setPicked(addDays(day, step))}
            />
            <Button onClick={() => setPicked(null)}>Bugün</Button>
            {view === 'day' ? (
              <Select<ResourceKind>
                allowClear
                placeholder="Tür"
                aria-label="Tür"
                style={{ width: 150 }}
                value={kind}
                options={KIND_OPTIONS}
                onChange={setKind}
              />
            ) : (
              <Select
                aria-label="Kaynak"
                style={{ width: 220 }}
                placeholder="Kuyu / makine"
                value={effectiveWeekResource}
                options={active.map((x) => ({ value: x.id, label: x.name }))}
                onChange={setWeekResource}
              />
            )}
          </Space>
          <div style={{ color: '#595959' }}>
            {view === 'day'
              ? `${dayLabel(day)} · saatler Türkiye saatidir`
              : `${dayLabel(monday)} - ${dayLabel(addDays(monday, 6))} haftası`}
            {' · '}
            Boş bir saate basarak o saat için talep açabilirsiniz; dolu bloğa basarak ayrıntıya
            gidersiniz.
          </div>
          {(calendar.error || resources.error) && (
            <Alert type="error" showIcon title={describeError(calendar.error ?? resources.error)} />
          )}
          {!resources.isPending && rows.length === 0 ? (
            <Alert type="info" showIcon title="Gösterilecek kuyu ya da makine yok." />
          ) : (
            <Timeline
              rows={rows}
              day={day}
              onBook={(row, d, time) => setBooking({ resourceId: row.resourceId, date: d, time })}
            />
          )}
          <Space size="middle" wrap style={{ fontSize: 12 }}>
            <span>
              <span style={{ background: '#ffd666', padding: '0 8px' }} /> Onay bekliyor
            </span>
            <span>
              <span style={{ background: '#69b1ff', padding: '0 8px' }} /> Onaylı
            </span>
            <span>
              <span style={{ background: '#95de64', padding: '0 8px' }} /> Kullanım girildi
            </span>
            <span>Kesikli kenar: iş gece yarısını aşıyor</span>
          </Space>
        </Space>
      </Card>
      {booking && (
        <CreateReservationModal
          open
          initial={booking}
          submit={submit}
          onClose={() => setBooking(null)}
        />
      )}
    </Space>
  );
}
