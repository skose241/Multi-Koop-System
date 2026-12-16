import { useState } from 'react';
import { Dialog, HelperText, Portal, Text, TextInput } from 'react-native-paper';
import { BigButton } from './BigButton';

interface Props {
  visible: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  /** Gerekçe en az bu kadar karakter olmalı (boşluklar sayılmaz). */
  minLength?: number;
  onConfirm: (reason: string) => void;
  onCancel: () => void;
  /** Pencerenin içinde gösterilen uyarı (ör. "İnternet yok, işlem yapılmadı"). Pencere ve gerekçe korunur. */
  notice?: string | null;
}

/** Gerekçe isteyen onay penceresi (ör. satış iptali). Gerekçe yetersizse onay düğmesi hata gösterir, istek gitmez. */
export function ReasonDialog({
  visible,
  title,
  message,
  confirmLabel,
  minLength = 3,
  onConfirm,
  onCancel,
  notice,
}: Props) {
  const [reason, setReason] = useState('');
  const [touched, setTouched] = useState(false);
  // Pencere kapanınca (iptal ya da işlem başarılı) gerekçe silinir; açık kalırken (ör. internet yok) korunur.
  const [wasVisible, setWasVisible] = useState(visible);
  if (wasVisible !== visible) {
    setWasVisible(visible);
    if (!visible) {
      setReason('');
      setTouched(false);
    }
  }
  const trimmed = reason.trim();
  const tooShort = trimmed.length < minLength;
  const close = () => {
    setReason('');
    setTouched(false);
    onCancel();
  };
  return (
    <Portal>
      <Dialog visible={visible} onDismiss={close}>
        <Dialog.Title>{title}</Dialog.Title>
        <Dialog.Content>
          <Text variant="bodyLarge">{message}</Text>
          <TextInput
            mode="outlined"
            label="Gerekçe"
            accessibilityLabel="Gerekçe"
            value={reason}
            onChangeText={setReason}
            maxLength={300}
            error={touched && tooShort}
            style={{ marginTop: 12, fontSize: 20 }}
          />
          <HelperText type="error" visible={touched && tooShort} style={{ fontSize: 15 }}>
            {`Gerekçe en az ${minLength} karakter olmalı.`}
          </HelperText>
          {notice && (
            <Text
              variant="bodyLarge"
              accessibilityLiveRegion="polite"
              style={{ color: '#B00020', fontWeight: '700' }}
            >
              {notice}
            </Text>
          )}
        </Dialog.Content>
        <Dialog.Actions>
          <BigButton mode="text" onPress={close}>
            Vazgeç
          </BigButton>
          <BigButton
            mode="text"
            onPress={() => {
              if (tooShort) {
                setTouched(true);
                return;
              }
              onConfirm(trimmed);
            }}
          >
            {confirmLabel}
          </BigButton>
        </Dialog.Actions>
      </Dialog>
    </Portal>
  );
}
