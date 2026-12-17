import { Alert, Space, Tag } from 'antd';
import { ApiError } from '../../api/errors';
import type {
  PoolWaterStatus,
  ReservationDto,
  ReservationResourceDto,
  ReservationStatus,
  ResourceKind,
} from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';

export const KIND_LABEL: Record<ResourceKind, string> = { Well: 'Su (kuyu)', Machine: 'Makine' };
export const KIND_OPTIONS = (Object.keys(KIND_LABEL) as ResourceKind[]).map((value) => ({
  value,
  label: KIND_LABEL[value],
}));

export const STATUS_LABEL: Record<ReservationStatus, string> = {
  Pending: 'Onay bekliyor',
  Approved: 'Onaylı',
  Rejected: 'Reddedildi',
  Cancelled: 'İptal edildi',
  Expired: 'Süresi düştü',
  Completed: 'Kullanım girildi',
  NotUsed: 'Kullanılmadı',
};

const STATUS_COLOR: Record<ReservationStatus, string> = {
  Pending: 'gold',
  Approved: 'blue',
  Rejected: 'red',
  Cancelled: 'default',
  Expired: 'default',
  Completed: 'green',
  NotUsed: 'default',
};

export const STATUS_OPTIONS = (Object.keys(STATUS_LABEL) as ReservationStatus[]).map((value) => ({
  value,
  label: STATUS_LABEL[value],
}));

export const POOL_STATUS_LABEL: Record<PoolWaterStatus, string> = {
  Sufficient: 'Yeterli',
  Low: 'Az',
  None: 'Yok',
};
const POOL_COLOR: Record<PoolWaterStatus, string> = {
  Sufficient: 'green',
  Low: 'orange',
  None: 'red',
};

/** Durum etiketi; süresi geçmiş ama işçi henüz düşürmemiş bekleyen talep "Süresi düştü" görünür (saati tutmaz). */
export function StatusTag({ reservation }: { reservation: ReservationDto }) {
  if (reservation.status === 'Pending' && reservation.isExpiredNow) {
    return <Tag color="default">Süresi düştü</Tag>;
  }
  return <Tag color={STATUS_COLOR[reservation.status]}>{STATUS_LABEL[reservation.status]}</Tag>;
}

export function PoolStatusTag({ status }: { status: PoolWaterStatus }) {
  return <Tag color={POOL_COLOR[status]}>{`Havuzda su: ${POOL_STATUS_LABEL[status]}`}</Tag>;
}

/** Satırdaki işaretler: kendi talebini onayladı, sınır aşıldı, saat değiştirildi, geç girilen kullanım, çiftçi adına. */
export function ReservationFlags({ reservation: r }: { reservation: ReservationDto }) {
  return (
    <Space size={4} wrap>
      {r.requestedOnBehalf && <Tag color="purple">Çiftçi adına</Tag>}
      {r.selfApproved && <Tag color="volcano">Kendi talebini onayladı</Tag>}
      {r.exceededLimit && <Tag color="magenta">Sınır aşıldı</Tag>}
      {r.timeChanged && <Tag color="cyan">Saat değiştirildi</Tag>}
      {r.requestedResourceName && <Tag color="cyan">Kaynak değiştirildi</Tag>}
      {r.lateEntered && <Tag color="geekblue">Geç girilen kullanım</Tag>}
      {r.correctionCount !== 0 && Number(r.correctionCount) > 0 && (
        <Tag>{`Düzeltildi (${String(r.correctionCount)})`}</Tag>
      )}
    </Space>
  );
}

/** Aşılan sınırların adları (sunucunun işaretlerinden). */
export function exceededLimitNames(r: {
  exceededMaxDuration?: boolean | null;
  exceededMinGap?: boolean | null;
  exceededOpenLimit?: boolean | null;
}): string[] {
  const names: string[] = [];
  if (r.exceededMaxDuration) names.push('tek seferlik üst süre sınırı');
  if (r.exceededMinGap) names.push('iki rezervasyon arası en az süre');
  if (r.exceededOpenLimit) names.push('makinede açık talep sayısı sınırı');
  return names;
}

const LIMIT_CODES = ['reservation_max_duration', 'reservation_min_gap', 'reservation_open_limit'];

/** Sunucu, personelin gerekçeyle aşabileceği bir sınır ihlali mi bildirdi? (Çakışma asla bu kapsamda değildir.) */
export function isOverridable(e: unknown): e is ApiError {
  return (
    e instanceof ApiError &&
    e.status === 409 &&
    e.canOverride === true &&
    e.code !== undefined &&
    LIMIT_CODES.includes(e.code)
  );
}

/** Sunucu gerekçeyi en az 3 karakter ister. */
export const MIN_REASON = 3;
export function reasonError(reason: string): string | undefined {
  const n = reason.trim().length;
  if (n === 0) return 'Gerekçe yazın.';
  return n < MIN_REASON ? `Gerekçe en az ${MIN_REASON} karakter olmalı.` : undefined;
}

/** İhlal edilen sınırların adları (yanıttaki işaretlerden; işaret yoksa hata kodundan). */
export function violatedLimitNames(e: ApiError): string[] {
  const names = exceededLimitNames({
    exceededMaxDuration: e.maxDuration,
    exceededMinGap: e.minGap,
    exceededOpenLimit: e.openLimit,
  });
  if (names.length > 0) return names;
  if (e.code === 'reservation_max_duration') return ['tek seferlik üst süre sınırı'];
  if (e.code === 'reservation_min_gap') return ['iki rezervasyon arası en az süre'];
  return ['makinede açık talep sayısı sınırı'];
}

/** Rezervasyon ekranlarında hata metni; fiyat yokluğu süt değil su/makine ücreti olarak anlatılır. */
export function describeReservationError(error: unknown): string {
  if (error instanceof ApiError && error.code === 'price_not_defined') {
    return 'Bu kuyu/makine için saat ücreti tanımlı değil. Muhasebe "Fiyatlar" ekranından saat ücretini girmeden talep onaylanamaz; ücretin geçerli olmadığı bir gün için kullanım saati de kaydedilemez.';
  }
  return describeError(error);
}

/** Sınır aşımı: hangi sınırın aşıldığını yazar; gerekçe alanı ayrıca forma konur. */
export function OverrideNotice({ error }: { error: ApiError }) {
  return (
    <Alert
      type="warning"
      showIcon
      title={`Aşılan sınır: ${violatedLimitNames(error).join(', ')}`}
      description={
        <>
          {error.detail ? <div>{error.detail}</div> : null}
          <div>
            Yine de devam etmek için gerekçe yazın. Kayıt &quot;sınır aşıldı&quot; olarak
            işaretlenir ve yönetim kurulu bunları süzebilir. Çakışma bu şekilde aşılamaz.
          </div>
        </>
      }
    />
  );
}

/** Havuzda su az / yok uyarısı (kuyu seçiliyken). */
export function PoolWarning({ resource }: { resource: ReservationResourceDto | undefined }) {
  if (!resource || resource.kind !== 'Well' || !resource.poolWaterStatus) return null;
  if (resource.poolWaterStatus === 'Sufficient') return null;
  const none = resource.poolWaterStatus === 'None';
  return (
    <Alert
      type={none ? 'error' : 'warning'}
      showIcon
      title={
        none
          ? `${resource.poolName ?? 'Havuz'} havuzunda su yok`
          : `${resource.poolName ?? 'Havuz'} havuzunda su az`
      }
      description={
        none
          ? 'Bu kuyuya yeni talep alınamaz ve onaylanamaz. Önceden onaylanmış rezervasyonlar kendiliğinden iptal olmaz.'
          : 'Talep ve onay mümkündür; çiftçiyi suyun az olduğu konusunda bilgilendirin.'
      }
    />
  );
}

export function kindOf(r: { kind: ResourceKind }): string {
  return KIND_LABEL[r.kind];
}
