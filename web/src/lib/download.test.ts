import { saveBlob } from './download';

describe('saveBlob', () => {
  afterEach(() => vi.useRealTimers());

  it('nesne adresini indirme başlayana kadar (10 sn) iptal etmez', () => {
    vi.useFakeTimers();
    URL.createObjectURL = vi.fn(() => 'blob:x');
    URL.revokeObjectURL = vi.fn();
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    saveBlob(new Blob(['a']), 'a.xlsx');
    expect(click).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(9_000);
    expect(URL.revokeObjectURL).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1_500);
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:x');
    click.mockRestore();
  });
});
