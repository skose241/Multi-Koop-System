import { ApiOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Empty, Segmented, Space, Table, Tag } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useGetMyMilkRoute } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type {
  MilkSession,
  MyRouteHouseholdDto,
  MySessionStatusDto,
} from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { KgInput } from '../../components/KgInput';
import { describeError } from '../../lib/errorMessages';
import { formatQuantity } from '../../lib/format';
import { milkDateBounds } from '../../lib/milkDates';
import { turkeyToday } from '../../lib/turkeyTime';
import { EntryErrorAlert } from './ExistingRecordNotice';
import { SESSIONS } from './labels';
import { defaultSession } from './RecordEntryPage';
import { useMilkEntry } from './useMilkEntry';

function StatusCell({ status }: { status: MySessionStatusDto }) {
  if (!status.recorded) return <Tag>Girilmedi</Tag>;
  const tag = <Tag color="green">{formatQuantity(status.kg)} kg</Tag>;
  return status.recordId ? <Link to={`/sut/kayitlar/${status.recordId}`}>{tag}</Link> : tag;
}

/** Bir satırın hızlı girişi: kendi UUID'si ve durumu vardır (hata sonrası aynı UUID ile yeniden denenir). */
function QuickEntry({
  householdId,
  date,
  session,
  isToday,
}: {
  householdId: string;
  date: string;
  session: MilkSession;
  isToday: boolean;
}) {
  const entry = useMilkEntry({ householdId, date, session });
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault();
        void entry.submit();
      }}
    >
      <Space orientation="vertical" size={4}>
        <Space wrap>
          <KgInput
            size="small"
            width={130}
            aria-label="Miktar (kg)"
            value={entry.kgText}
            onChange={entry.setKgText}
          />
          <Button
            size="small"
            icon={<ApiOutlined />}
            loading={entry.reading}
            disabled={!isToday}
            onClick={() => void entry.readDevice()}
          >
            Cihazdan oku
          </Button>
          <Button
            size="small"
            type="primary"
            loading={entry.submitting}
            disabled={entry.submitting}
            htmlType="submit"
          >
            Kaydet
          </Button>
        </Space>
        {entry.kgError && <span style={{ color: '#cf1322', fontSize: 12 }}>{entry.kgError}</span>}
        <EntryErrorAlert error={entry.error} />
      </Space>
    </form>
  );
}

/** Toplayıcının listesi: güzergahındaki haneler sıralı, sabah/akşam durumu ve hızlı kg girişi. */
export default function MyRoutePage() {
  const { hasPermission } = useAuth();
  const bounds = milkDateBounds(hasPermission(P.MilkRecordCorrectAny));
  const [date, setDate] = useState(turkeyToday());
  const [session, setSession] = useState<MilkSession>(defaultSession);
  const { data, isPending, error } = useGetMyMilkRoute({ date });
  const isToday = date === turkeyToday();

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title={isToday ? 'Bugünkü listem' : 'Listem'}
        extra={<Link to="/sut/kayit">Güzergah dışı hane için kayıt gir</Link>}
      >
        <Space wrap size="middle">
          <DatePicker
            allowClear={false}
            format="DD.MM.YYYY"
            value={dayjs(date)}
            disabledDate={(d) => {
              const day = d.format('YYYY-MM-DD');
              return day > bounds.max || (bounds.min !== null && day < bounds.min);
            }}
            onChange={(d) => {
              if (d) setDate(d.format('YYYY-MM-DD'));
            }}
            aria-label="Tarih"
          />
          <Segmented<MilkSession> options={SESSIONS} value={session} onChange={setSession} />
        </Space>
      </Card>
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      {!isPending && !error && (data?.data.routes.length ?? 0) === 0 && (
        <Empty description="Size atanmış aktif bir güzergah yok." />
      )}
      {(data?.data.routes ?? []).map((route) => (
        <Card key={route.routeId} title={route.name} size="small">
          <Table<MyRouteHouseholdDto>
            rowKey="householdId"
            size="small"
            pagination={false}
            dataSource={route.households}
            columns={[
              { title: 'Sıra', dataIndex: 'sortOrder', width: 60 },
              { title: 'Üye no', dataIndex: 'memberNo', width: 90 },
              { title: 'Hane', dataIndex: 'displayName' },
              { title: 'Sabah', render: (_, h) => <StatusCell status={h.morning} /> },
              { title: 'Akşam', render: (_, h) => <StatusCell status={h.evening} /> },
              {
                title: `${SESSIONS.find((s) => s.value === session)?.label} girişi`,
                render: (_, h) =>
                  (session === 'Morning' ? h.morning : h.evening).recorded ? (
                    <span style={{ color: '#8c8c8c' }}>Kayıtlı</span>
                  ) : (
                    <QuickEntry
                      key={`${h.householdId}|${date}|${session}`}
                      householdId={h.householdId}
                      date={date}
                      session={session}
                      isToday={isToday}
                    />
                  ),
              },
            ]}
          />
        </Card>
      ))}
    </Space>
  );
}
