import { ArrowDownOutlined, ArrowUpOutlined, DeleteOutlined } from '@ant-design/icons';
import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  Select,
  Skeleton,
  Space,
  Switch,
  Table,
} from 'antd';
import { useEffect, useState } from 'react';
import { Link, useBlocker, useParams } from 'react-router-dom';
import {
  useGetMilkRoute,
  useListMilkCollectors,
  useListMilkRouteAssignments,
  useSetMilkRouteCollectors,
  useSetMilkRouteHouseholds,
  useUpdateMilkRoute,
} from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { RouteDetailDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { useDebounced } from '../../lib/useDebounced';

export default function RouteDetailPage() {
  const { id = '' } = useParams();
  const { data, isPending, error } = useGetMilkRoute(id);
  if (isPending) return <Skeleton active />;
  if (error || !data) {
    return <Alert type="error" showIcon title={describeError(error, 'Güzergah yüklenemedi.')} />;
  }
  const detail = data.data;
  // Sunucudaki durum değişince (kayıt sonrası) alt formlar yeni değerlerle yeniden başlar.
  const infoKey = `${detail.route.name}|${String(detail.route.isActive)}`;
  const collectorsKey = detail.route.collectors.map((c) => c.userId).join(',');
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Link to="/sut/guzergahlar">← Güzergahlar</Link>
      <RouteInfoCard key={infoKey} detail={detail} />
      <CollectorsCard key={`c-${collectorsKey}`} detail={detail} />
      {/* Anahtar yok: sunucu verisi değişince yerel düzenleme silinmez; çakışma kartın içinde ele alınır. */}
      <HouseholdsCard detail={detail} />
    </Space>
  );
}

function useAfterRouteChange() {
  const client = useQueryClient();
  return () => invalidateByPrefix(client, '/api/milk');
}

function RouteInfoCard({ detail }: { detail: RouteDetailDto }) {
  const { message } = App.useApp();
  const [name, setName] = useState(detail.route.name);
  const [isActive, setIsActive] = useState(detail.route.isActive);
  const update = useUpdateMilkRoute();
  const after = useAfterRouteChange();
  const trimmed = name.trim();
  const nameError = trimmed === '' ? 'Güzergah adı zorunludur.' : null;
  const dirty = trimmed !== detail.route.name || isActive !== detail.route.isActive;

  const save = async () => {
    try {
      await update.mutateAsync({ id: detail.route.id, data: { name: trimmed, isActive } });
      void message.success('Güzergah güncellendi.');
      await after();
    } catch (e) {
      void message.error(describeError(e));
    }
  };

  return (
    <Card title="Güzergah bilgileri">
      <Form layout="vertical" onFinish={() => void save()}>
        <Form.Item label="Ad" validateStatus={nameError ? 'error' : undefined} help={nameError}>
          <Input
            style={{ maxWidth: 360 }}
            maxLength={100}
            value={name}
            onChange={(e) => setName(e.target.value)}
            aria-label="Güzergah adı"
          />
        </Form.Item>
        <Form.Item label="Aktif">
          <Switch checked={isActive} onChange={setIsActive} aria-label="Aktif" />
          <span style={{ marginLeft: 8, color: '#8c8c8c' }}>
            Pasif güzergah toplayıcıların listesinde görünmez.
          </span>
        </Form.Item>
        <Button
          type="primary"
          htmlType="submit"
          disabled={!dirty || nameError !== null}
          loading={update.isPending}
        >
          Bilgileri kaydet
        </Button>
      </Form>
    </Card>
  );
}

function CollectorsCard({ detail }: { detail: RouteDetailDto }) {
  const { message } = App.useApp();
  const collectors = useListMilkCollectors();
  const initial = detail.route.collectors.map((c) => c.userId);
  const [selected, setSelected] = useState<string[]>(initial);
  const save = useSetMilkRouteCollectors();
  const after = useAfterRouteChange();
  const dirty = selected.join(',') !== initial.join(',');

  // Atanmış ama artık atanabilir olmayan kullanıcılar da seçenekte kalsın (adıyla görünsün).
  const options = new Map<string, string>();
  for (const c of detail.route.collectors) options.set(c.userId, c.fullName);
  for (const c of collectors.data?.data ?? []) options.set(c.userId, c.fullName);

  const onSave = async () => {
    try {
      await save.mutateAsync({ id: detail.route.id, data: { userIds: selected } });
      void message.success('Toplayıcılar güncellendi.');
      await after();
    } catch (e) {
      void message.error(describeError(e));
    }
  };

  return (
    <Card title="Toplayıcılar">
      <Space orientation="vertical" style={{ display: 'flex' }}>
        <Select
          mode="multiple"
          style={{ width: '100%', maxWidth: 520 }}
          placeholder="Toplayıcı seçin"
          loading={collectors.isPending}
          value={selected}
          onChange={setSelected}
          options={[...options].map(([value, label]) => ({ value, label }))}
          optionFilterProp="label"
          aria-label="Toplayıcılar"
        />
        {collectors.error && (
          <Alert type="error" showIcon title={describeError(collectors.error)} />
        )}
        <Button
          type="primary"
          disabled={!dirty}
          loading={save.isPending}
          onClick={() => void onSave()}
        >
          Toplayıcıları kaydet
        </Button>
      </Space>
    </Card>
  );
}

interface EditRow {
  householdId: string;
  memberNo: string;
  displayName: string;
  /** Başka bir güzergahtan eklendiyse o güzergahın adı (taşıma onayı için). */
  fromRouteName: string | null;
}

function HouseholdsCard({ detail }: { detail: RouteDetailDto }) {
  const { message, modal } = App.useApp();
  const initial: EditRow[] = detail.households.map((h) => ({
    householdId: h.householdId,
    memberNo: h.memberNo,
    displayName: h.displayName,
    fromRouteName: null,
  }));
  const serverKey = initial.map((r) => r.householdId).join(',');
  // Düzenlemenin başladığı sunucu durumu. Sunucu verisi değişirse ve yerel düzenleme yoksa sessizce yenilenir;
  // yerel düzenleme varsa korunur ve çakışma uyarısı gösterilir.
  const [baseline, setBaseline] = useState({ key: serverKey, rows: initial });
  const [rows, setRows] = useState<EditRow[]>(initial);
  const [text, setText] = useState('');
  const search = useDebounced(text.trim());
  const enabled = search.length >= 2;
  const assignments = useListMilkRouteAssignments({ search, pageSize: 20 }, { query: { enabled } });
  const save = useSetMilkRouteHouseholds();
  const after = useAfterRouteChange();

  const dirty = rows.map((r) => r.householdId).join(',') !== baseline.key;
  if (baseline.key !== serverKey && !dirty) {
    setBaseline({ key: serverKey, rows: initial });
    setRows(initial);
  }
  const conflict = baseline.key !== serverKey && dirty;
  const reload = () => {
    setBaseline({ key: serverKey, rows: initial });
    setRows(initial);
  };

  // Kaydedilmemiş düzenlemeyle ayrılma: sayfa içi geçiş ve sekme kapatma/yenileme.
  const blocker = useBlocker(dirty);
  useEffect(() => {
    if (blocker.state !== 'blocked') return;
    modal.confirm({
      title: 'Kaydedilmemiş değişiklikler var',
      content: 'Sayfadan ayrılırsanız güzergah hanelerindeki değişiklikler kaybolur.',
      okText: 'Ayrıl',
      cancelText: 'Kal',
      onOk: () => blocker.proceed(),
      onCancel: () => blocker.reset(),
    });
  }, [blocker, modal]);
  useEffect(() => {
    if (!dirty) return;
    const handler = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', handler);
    return () => window.removeEventListener('beforeunload', handler);
  }, [dirty]);
  const inList = new Set(rows.map((r) => r.householdId));
  const candidates = enabled
    ? (assignments.data?.data.items ?? []).filter((a) => !inList.has(a.householdId))
    : [];

  const add = (householdId: string) => {
    const a = candidates.find((c) => c.householdId === householdId);
    if (!a) return;
    setRows((rs) => [
      ...rs,
      {
        householdId: a.householdId,
        memberNo: a.memberNo,
        displayName: a.displayName,
        fromRouteName:
          a.routeId && a.routeId !== detail.route.id ? (a.routeName ?? 'başka güzergah') : null,
      },
    ]);
    setText('');
  };
  const move = (index: number, delta: -1 | 1) =>
    setRows((rs) => {
      const target = index + delta;
      if (target < 0 || target >= rs.length) return rs;
      const copy = [...rs];
      [copy[index], copy[target]] = [copy[target]!, copy[index]!];
      return copy;
    });
  const remove = (index: number) => setRows((rs) => rs.filter((_, i) => i !== index));

  const doSave = async (moveFromOtherRoutes: boolean) => {
    try {
      await save.mutateAsync({
        id: detail.route.id,
        data: { householdIds: rows.map((r) => r.householdId), moveFromOtherRoutes },
      });
      void message.success('Güzergah haneleri kaydedildi.');
      const saved = rows.map((r) => ({ ...r, fromRouteName: null }));
      setBaseline({ key: saved.map((r) => r.householdId).join(','), rows: saved });
      setRows(saved);
      await after();
    } catch (e) {
      void message.error(describeError(e));
    }
  };

  const onSave = () => {
    const moving = rows.filter((r) => r.fromRouteName !== null);
    if (moving.length === 0) {
      void doSave(false);
      return;
    }
    modal.confirm({
      title: 'Haneler diğer güzergahtan taşınsın mı?',
      content: (
        <div>
          Aşağıdaki haneler şu an başka bir güzergahta. Kaydederseniz oradan çıkarılıp bu güzergaha
          taşınırlar:
          <ul>
            {moving.map((r) => (
              <li key={r.householdId}>
                {r.memberNo} · {r.displayName} (şu an: {r.fromRouteName})
              </li>
            ))}
          </ul>
        </div>
      ),
      okText: 'Taşı ve kaydet',
      cancelText: 'Vazgeç',
      onOk: () => doSave(true),
    });
  };

  return (
    <Card
      title={`Haneler (${rows.length})`}
      extra={
        <Space>
          <Button disabled={!dirty} onClick={() => setRows(baseline.rows)}>
            Değişiklikleri geri al
          </Button>
          <Button type="primary" disabled={!dirty} loading={save.isPending} onClick={onSave}>
            Sırayı ve haneleri kaydet
          </Button>
        </Space>
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        {conflict && (
          <Alert
            type="warning"
            showIcon
            title="Güzergah başka biri tarafından değiştirildi."
            description="Değişikliklerinizi kaydederseniz onun değişikliklerinin üzerine yazılır."
            action={
              <Space>
                <Button size="small" onClick={reload}>
                  Yenile
                </Button>
                <Button size="small" type="primary" onClick={onSave}>
                  Yine de kaydet
                </Button>
              </Space>
            }
          />
        )}
        <Select
          showSearch={{ filterOption: false, onSearch: setText }}
          style={{ width: 420, maxWidth: '100%' }}
          placeholder="Hane eklemek için üye no ya da ad ile arayın"
          aria-label="Hane ekle"
          value={null}
          searchValue={text}
          loading={enabled && assignments.isFetching}
          notFoundContent={enabled ? 'Hane bulunamadı' : 'Aramak için en az 2 karakter yazın'}
          options={candidates.map((a) => ({
            value: a.householdId,
            label: `${a.memberNo} · ${a.displayName}${
              a.routeId && a.routeId !== detail.route.id ? ` (şu an: ${a.routeName ?? '-'})` : ''
            }`,
          }))}
          onChange={(v: string | null) => v && add(v)}
        />
        <Table<EditRow>
          rowKey="householdId"
          size="small"
          pagination={false}
          dataSource={rows}
          locale={{ emptyText: 'Bu güzergahta hane yok' }}
          columns={[
            { title: 'Sıra', width: 70, render: (_, __, i) => i + 1 },
            { title: 'Üye no', dataIndex: 'memberNo', width: 100 },
            { title: 'Hane', dataIndex: 'displayName' },
            {
              title: 'Not',
              render: (_, r) =>
                r.fromRouteName ? (
                  <span style={{ color: '#d46b08' }}>Taşınacak: {r.fromRouteName}</span>
                ) : null,
            },
            {
              title: '',
              width: 160,
              render: (_, r, i) => (
                <Space>
                  <Button
                    size="small"
                    icon={<ArrowUpOutlined />}
                    disabled={i === 0}
                    onClick={() => move(i, -1)}
                    aria-label={`${r.displayName} yukarı`}
                  />
                  <Button
                    size="small"
                    icon={<ArrowDownOutlined />}
                    disabled={i === rows.length - 1}
                    onClick={() => move(i, 1)}
                    aria-label={`${r.displayName} aşağı`}
                  />
                  <Button
                    size="small"
                    danger
                    icon={<DeleteOutlined />}
                    onClick={() => remove(i)}
                    aria-label={`${r.displayName} çıkar`}
                  />
                </Space>
              ),
            },
          ]}
        />
      </Space>
    </Card>
  );
}
