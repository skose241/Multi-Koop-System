import { render, screen, fireEvent } from '@testing-library/react-native';
import App from '../App';

export async function renderApp() {
  return render(<App />);
}

export async function typeInto(label: string, text: string) {
  await fireEvent.changeText(await screen.findByLabelText(label), text);
}

export async function press(label: string | RegExp) {
  await fireEvent.press(await screen.findByLabelText(label));
}
