import { Dialog, Portal, Text } from 'react-native-paper';
import { BigButton } from './BigButton';

export interface Outcome {
  title: string;
  message: string;
}

/** Kaydırılan listelerde işlem sonucunu (başarı, hata, "sonuç belirsiz") kaçırılamayacak biçimde söyler. */
export function OutcomeDialog({
  outcome,
  onClose,
}: {
  outcome: Outcome | null;
  onClose: () => void;
}) {
  return (
    <Portal>
      <Dialog visible={outcome !== null} onDismiss={onClose}>
        <Dialog.Title>{outcome?.title ?? ''}</Dialog.Title>
        <Dialog.Content>
          <Text variant="bodyLarge">{outcome?.message ?? ''}</Text>
        </Dialog.Content>
        <Dialog.Actions>
          <BigButton mode="text" onPress={onClose}>
            Tamam
          </BigButton>
        </Dialog.Actions>
      </Dialog>
    </Portal>
  );
}
