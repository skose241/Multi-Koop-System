import { ApiOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Form, Segmented, Space } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import type { MilkSession } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { KgInput } from '../../components/KgInput';
import { formatQuantity } from '../../lib/format';
import { milkDateBounds } from '../../lib/milkDates';
import { inTurkey, turkeyToday } from '../../lib/turkeyTime';
import { EntryErrorAlert } from './ExistingRecordNotice';
import { HouseholdSearchSelect, type HouseholdChoice } from './HouseholdSearchSelect';
import { SESSIONS } from './labels';
import { useMilkEntry, type MilkEntryResult } from './useMilkEntry';

export function defaultSession(): MilkSession {
  return inTurkey().hour() < 14 ? 'Morning' : 'Evening';
}

/** Tek tek süt kaydı girişi (arama ile herhangi bir hane; güzergah dışıysa sunucu işaretler). */
export default function RecordEntryPage() {
  const { hasPermission } = useAuth();
  // Muhasebe (CorrectAny) sınırsız geriye, toplayıcı en çok 2 gün geriye kayıt girer; gelecek yok.
  const bounds = milkDateBounds(hasPermission(P.MilkRecordCorrectAny));
  const canDevice = hasPermission(P.MilkRecordCreate);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [date, setDate] = useState(turkeyToday());
  const [session, setSession] = useState<MilkSession>(defaultSession);
  const [done, setDone] = useState<MilkEntryResult | null>(null);

  const entry = useMilkEntry({ householdId: household?.id ?? null, date, session });
  const isToday = date === turkeyToday();

  const onSubmit = async () => {
    setDone(null);
    const result = await entry.submit();
    if (result) {
      setDone(result);
      setHousehold(null);
    }
  };

  return (
    <Card title="Süt kaydı gir" style={{ maxWidth: 720 }}>
      <Form layout="vertical" onFinish={() => void onSubmit()}>
        <Form.Item label="Tarih">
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
          {bounds.min !== null && (
            <div style={{ color: '#8c8c8c', fontSize: 12 }}>
              En çok 2 gün öncesine kadar kayıt girebilirsiniz.
            </div>
          )}
        </Form.Item>
        <Form.Item label="Sağım">
          <Segmented<MilkSession> options={SESSIONS} value={session} onChange={setSession} />
        </Form.Item>
        <Form.Item label="Hane">
          <HouseholdSearchSelect value={household} onChange={setHousehold} />
        </Form.Item>
        <Form.Item
          label="Miktar"
          validateStatus={entry.kgError ? 'error' : undefined}
          help={entry.kgError ?? 'Örnek: 23,5 (en çok 3 ondalık; binlik ayracı ".")'}
        >
          <Space wrap>
            <KgInput aria-label="Miktar (kg)" value={entry.kgText} onChange={entry.setKgText} />
            {canDevice && (
              <Button
                icon={<ApiOutlined />}
                loading={entry.reading}
                disabled={!household || !isToday}
                onClick={() => void entry.readDevice()}
                title={isToday ? undefined : 'Cihaz okuması yalnızca bugün için kullanılır'}
              >
                Cihazdan oku
              </Button>
            )}
          </Space>
          {entry.device && (
            <div style={{ color: '#8c8c8c', fontSize: 12 }}>
              Cihaz okuması: {formatQuantity(entry.device.kg)} kg (değiştirirseniz elle giriş
              sayılır).
            </div>
          )}
        </Form.Item>
        <Space orientation="vertical" style={{ display: 'flex' }}>
          <EntryErrorAlert error={entry.error} />
          {done && (
            <Alert
              type="success"
              showIcon
              title={
                done.alreadyExisted
                  ? 'Bu kayıt daha önce zaten kaydedilmişti.'
                  : `Kayıt eklendi: ${formatQuantity(done.kg)} kg.`
              }
              description={<Link to={`/sut/kayitlar/${done.recordId}`}>Kayıt ayrıntısı</Link>}
            />
          )}
          <Button
            type="primary"
            htmlType="submit"
            loading={entry.submitting}
            disabled={!household || entry.submitting}
          >
            Kaydet
          </Button>
        </Space>
      </Form>
    </Card>
  );
}
