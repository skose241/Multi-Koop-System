import { Tooltip } from 'antd';
import { Link } from 'react-router-dom';
import type { ReservationDto } from '../../api/generated/model';
import { turkeyNowWall } from '../../lib/turkeyTime';
import { STATUS_LABEL } from './labels';
import { clipToDay, formatRange } from './time';

export interface TimelineRow {
  key: string;
  label: string;
  sub?: string;
  /** Boş saate basılınca talep açılacak kaynak. */
  resourceId: string;
  items: ReservationDto[];
  /** Boş saate tıklayarak talep açılabilir mi? */
  bookable: boolean;
  /** Satırın günü (hafta görünümünde satıra göre değişir); verilmezse sayfa günü. */
  day?: string;
}

const HOURS = Array.from({ length: 24 }, (_, i) => i);
const COLOR: Record<string, string> = {
  Pending: '#ffd666',
  Approved: '#69b1ff',
  Completed: '#95de64',
};

function blockColor(r: ReservationDto): string {
  return COLOR[r.status] ?? '#d9d9d9';
}

/**
 * Sade zaman çizelgesi: her satır bir kaynak (ya da haftalık görünümde bir gün), 24 saatlik şerit.
 * Saatler Türkiye saatiyle çizilir; gece yarısını aşan iş her iki günde de görünür (devam okuyla).
 * Boş saate basılırsa o saat için talep açma kısayolu çalışır.
 */
export function Timeline({
  rows,
  day,
  onBook,
}: {
  rows: TimelineRow[];
  day: string;
  onBook: (row: TimelineRow, day: string, time: string) => void;
}) {
  const nowWall = turkeyNowWall();
  return (
    <div style={{ overflowX: 'auto' }}>
      <div style={{ minWidth: 900 }}>
        <div style={{ display: 'flex' }}>
          <div style={{ width: 190, flex: 'none' }} />
          <div style={{ flex: 1, display: 'flex' }} aria-hidden="true">
            {HOURS.map((h) => (
              <div
                key={h}
                style={{
                  flex: 1,
                  fontSize: 11,
                  color: '#8c8c8c',
                  borderLeft: '1px solid #f0f0f0',
                  paddingLeft: 2,
                }}
              >
                {String(h).padStart(2, '0')}
              </div>
            ))}
          </div>
        </div>
        {rows.map((row) => {
          const rowDay = row.day ?? day;
          return (
            <div
              key={row.key}
              role="group"
              aria-label={`${row.label} ${rowDay}`}
              style={{ display: 'flex', borderTop: '1px solid #f0f0f0', minHeight: 44 }}
            >
              <div style={{ width: 190, flex: 'none', padding: '4px 8px 4px 0' }}>
                <div style={{ fontWeight: 500 }}>{row.label}</div>
                {row.sub && <div style={{ fontSize: 12, color: '#8c8c8c' }}>{row.sub}</div>}
              </div>
              <div style={{ flex: 1, position: 'relative', display: 'flex' }}>
                {HOURS.map((h) => {
                  const time = `${String(h).padStart(2, '0')}:00`;
                  const past = `${rowDay} ${time}` < nowWall.slice(0, 13) + ':00';
                  const disabled = !row.bookable || past;
                  return (
                    <button
                      key={h}
                      type="button"
                      disabled={disabled}
                      aria-label={`${row.label} ${rowDay} ${time} boş, talep aç`}
                      onClick={() => onBook(row, rowDay, time)}
                      style={{
                        flex: 1,
                        border: 0,
                        borderLeft: '1px solid #f0f0f0',
                        background: past ? '#fafafa' : 'transparent',
                        cursor: disabled ? 'default' : 'pointer',
                        padding: 0,
                      }}
                    />
                  );
                })}
                {row.items
                  .filter((r) => !(r.status === 'Pending' && r.isExpiredNow))
                  .map((r) => {
                    const seg = clipToDay(r.startAt, r.endAt, rowDay);
                    if (!seg) return null;
                    const text = `${r.resourceName} · ${r.memberNo} ${r.householdName} · ${formatRange(r.startAt, r.endAt)} · ${STATUS_LABEL[r.status]}`;
                    return (
                      <Tooltip key={r.id} title={text}>
                        <Link
                          to={`/rezervasyonlar/${r.id}`}
                          aria-label={`Dolu: ${text}`}
                          style={{
                            position: 'absolute',
                            top: 4,
                            bottom: 4,
                            left: `${seg.leftPct}%`,
                            width: `${seg.widthPct}%`,
                            background: blockColor(r),
                            color: '#262626',
                            borderRadius: 4,
                            border: r.exceededLimit ? '2px solid #c41d7f' : '1px solid #8c8c8c',
                            borderLeftStyle: seg.continuesBefore ? 'dashed' : undefined,
                            borderRightStyle: seg.continuesAfter ? 'dashed' : undefined,
                            overflow: 'hidden',
                            whiteSpace: 'nowrap',
                            textOverflow: 'ellipsis',
                            fontSize: 12,
                            padding: '0 4px',
                            lineHeight: '32px',
                          }}
                        >
                          {seg.continuesBefore ? '◀ ' : ''}
                          {r.memberNo} {r.householdName}
                          {seg.continuesAfter ? ' ▶' : ''}
                        </Link>
                      </Tooltip>
                    );
                  })}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}
