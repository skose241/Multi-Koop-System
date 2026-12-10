import { render, screen } from '@testing-library/react';
import { SummaryCards } from './StatementView';

const base = {
  carryIn: '0.00',
  milkEarnings: '0.00',
  deductions: '300.25',
  payouts: '0.00',
  closingBalance: '-300.25',
};

describe('Dönem özeti işaretleri', () => {
  it('kesinti eksi, sıfır ödeme işaretsiz gösterilir', () => {
    render(<SummaryCards summary={base} />);
    expect(screen.getAllByText('-300,25 TL').length).toBeGreaterThan(0);
    expect(screen.queryByText(/-\s*0,00 TL/)).not.toBeInTheDocument();
  });

  it('kapalı dönemdeki kesintinin düzeltmesi hanenin lehine artı gösterilir', () => {
    render(<SummaryCards summary={{ ...base, deductions: '-50.00', closingBalance: '75.00' }} />);
    expect(screen.getByText('+50,00 TL')).toBeInTheDocument();
    expect(screen.queryByText(/-\s*-/)).not.toBeInTheDocument();
  });
});
