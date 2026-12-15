import { Alert, Card, Space, Statistic, Table } from 'antd';
import type { AdvanceDecisionContextDto, AdvancePeriodContextDto } from '../../api/generated/model';
import { Money, SignedMoney } from '../../components/Money';
import { periodLabel } from '../../lib/period';
import { SummaryCards } from '../ledger/StatementView';

/**
 * Karar bilgisi: hanenin güncel bakiyesi, açık dönem süt alacağı, dönemde ödenen avanslar ve kapanmamış önceki
 * dönemler. Rakamlar sunucudan gelir; burada hesap yapılmaz.
 */
export function DecisionContext({ context }: { context: AdvanceDecisionContextDto }) {
  return (
    <Card
      size="small"
      title={
        context.period
          ? `Hanenin durumu · açık dönem ${periodLabel(context.period)}`
          : 'Hanenin durumu'
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <SummaryCards summary={context.balance} />
        <Statistic
          title="Bu dönemde ödenen avanslar"
          valueRender={() => <Money value={context.advancesPaidInPeriod} />}
          value={0}
        />
        {context.previousOpenPeriods.length > 0 && (
          <>
            <Alert
              type="warning"
              showIcon
              title="Kapanmamış önceki dönem var"
              description="Aşağıdaki dönemler henüz kapanmadı; hakedişleri kesinleşmeden bakiyeleri değişebilir."
            />
            <Table<AdvancePeriodContextDto>
              rowKey={(p) => p.period.id}
              size="small"
              pagination={false}
              dataSource={context.previousOpenPeriods}
              columns={[
                { title: 'Dönem', render: (_, p) => periodLabel(p.period) },
                {
                  title: 'Süt alacağı',
                  align: 'right',
                  render: (_, p) => <Money value={p.balance.milkEarnings} />,
                },
                {
                  title: 'Kesintiler',
                  align: 'right',
                  render: (_, p) => <Money value={p.balance.deductions} />,
                },
                {
                  title: 'Bakiye',
                  align: 'right',
                  render: (_, p) => <SignedMoney value={p.balance.closingBalance} strong />,
                },
              ]}
            />
          </>
        )}
      </Space>
    </Card>
  );
}
