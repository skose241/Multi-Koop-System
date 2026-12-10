import { Text } from 'react-native-paper';
import type { MyVetRecordDto } from '../../api/generated/model';
import { InfoCard } from '../../components/InfoCard';
import { Row } from '../../components/Section';
import { Tag } from '../../components/Tag';
import { formatMoney, formatQuantity } from '../../lib/format';
import { checkKindLabel, paymentStatusLabel, vetUnitLabel } from '../../lib/labels';
import { formatTurkeyDate, formatTurkeyDateTime } from '../../lib/turkeyTime';

/** Çiftçinin veteriner işlemi. Sunucu iç not ve ödeme yöntemini hiç göndermez. */
export function VetRecordCard({
  record: r,
  showAnimals = true,
  showAmounts = true,
}: {
  record: MyVetRecordDto;
  showAnimals?: boolean;
  /** Tutar/ödeme satırları; `Vet.Records.View.Own` izni yoksa gösterilmez. */
  showAmounts?: boolean;
}) {
  const medicines = r.lines
    .filter((l) => l.kind === 'Medicine')
    .map((l) => `${l.name} (${formatQuantity(l.quantity)} ${vetUnitLabel(l.unit)})`)
    .join(', ');
  const tone = r.paymentStatus === 'Paid' ? 'good' : r.paymentStatus === 'Unpaid' ? 'bad' : 'warn';
  return (
    <InfoCard title={formatTurkeyDateTime(r.performedAt)}>
      <Text variant="bodyMedium">{`Veteriner: ${r.veterinarianName}`}</Text>
      {showAnimals && r.animals.length > 0 && (
        <Text variant="bodyMedium">{`Hayvan: ${r.animals.map((a) => a.earTag).join(', ')}`}</Text>
      )}
      <Text variant="titleMedium">{r.description}</Text>
      {medicines !== '' && <Text variant="bodyMedium">{`İlaçlar: ${medicines}`}</Text>}
      {showAmounts && (
        <>
          <Row label="Tutar">{formatMoney(r.total)}</Row>
          <Row label="Kalan borç">{formatMoney(r.outstanding)}</Row>
          <Tag tone={tone}>{`Ödeme: ${paymentStatusLabel(r.paymentStatus)}`}</Tag>
        </>
      )}
      {r.nextCheckDate && (
        <Text variant="bodyMedium">
          {`Sonraki kontrol: ${formatTurkeyDate(r.nextCheckDate)} · ${checkKindLabel(r.nextCheckKind)}`}
        </Text>
      )}
    </InfoCard>
  );
}
