import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useState } from 'react';
import { Text } from 'react-native-paper';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import type { AppStackParamList } from '../../navigation/types';

type Props = NativeStackScreenProps<AppStackParamList, 'Settings'>;

const FAILED_MESSAGE =
  'Çıkış yapılamadı: sunucuya ya da telefonun güvenli deposuna ulaşılamadı. Tekrar deneyin.';

export default function SettingsScreen({ navigation }: Props) {
  const { signOut } = useAuth();
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed, tick] = useNotice<string>();

  const doSignOut = async (force: boolean) => {
    if (busy) return;
    setBusy(true);
    setFailed(null);
    try {
      const ok = await signOut({ force });
      if (!ok) setFailed(FAILED_MESSAGE);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Screen scrollToTopKey={tick}>
      {failed && (
        <>
          <Notice kind="error">{failed}</Notice>
          <Text variant="bodyMedium">
            İsterseniz bu telefondaki oturumu bağlantısız da kapatabilirsiniz. Bu durumda sunucudaki
            oturum bir süre açık kalabilir.
          </Text>
          <BigButton mode="outlined" loading={busy} onPress={() => void doSignOut(false)}>
            Tekrar dene
          </BigButton>
          <BigButton mode="outlined" disabled={busy} onPress={() => void doSignOut(true)}>
            Yine de bu telefondan çık
          </BigButton>
        </>
      )}
      <BigButton mode="outlined" onPress={() => navigation.navigate('ChangePin')}>
        PIN değiştir
      </BigButton>
      <BigButton
        buttonColor="#B00020"
        loading={busy && !failed}
        disabled={busy}
        onPress={() => setConfirm(true)}
      >
        Çıkış yap
      </BigButton>
      <ConfirmDialog
        visible={confirm}
        title="Çıkış yapılsın mı?"
        message="Çıkış yaparsanız bu telefon tanınmaz olur; tekrar girişte PIN'iniz gerekir."
        confirmLabel="Evet, çıkış yap"
        onCancel={() => setConfirm(false)}
        onConfirm={() => {
          setConfirm(false);
          void doSignOut(false);
        }}
      />
    </Screen>
  );
}
