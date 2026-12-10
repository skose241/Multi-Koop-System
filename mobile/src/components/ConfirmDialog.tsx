import { Dialog, Portal, Text } from 'react-native-paper';
import { BigButton } from './BigButton';

interface Props {
  visible: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  cancelLabel?: string;
  onConfirm: () => void;
  onCancel: () => void;
}

export function ConfirmDialog({
  visible,
  title,
  message,
  confirmLabel,
  cancelLabel = 'Vazgeç',
  onConfirm,
  onCancel,
}: Props) {
  return (
    <Portal>
      <Dialog visible={visible} onDismiss={onCancel}>
        <Dialog.Title>{title}</Dialog.Title>
        <Dialog.Content>
          <Text variant="bodyLarge">{message}</Text>
        </Dialog.Content>
        <Dialog.Actions>
          <BigButton mode="text" onPress={onCancel}>
            {cancelLabel}
          </BigButton>
          <BigButton mode="text" onPress={onConfirm}>
            {confirmLabel}
          </BigButton>
        </Dialog.Actions>
      </Dialog>
    </Portal>
  );
}
