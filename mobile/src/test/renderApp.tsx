import { render, screen, fireEvent } from '@testing-library/react-native';
import { AppContent } from '../App';
import { createQueryClient } from '../queryClient';

export async function renderApp() {
  // gc zamanlayıcısı kurulmaz (süreci açık tutar), yeniden deneme beklemesi kısa.
  return render(
    <AppContent queryClient={createQueryClient({ gcTime: Infinity, retryDelay: 1 })} />,
  );
}

export async function typeInto(label: string, text: string) {
  await fireEvent.changeText(await screen.findByLabelText(label), text);
}

export async function press(label: string | RegExp) {
  await fireEvent.press(await screen.findByLabelText(label));
}
