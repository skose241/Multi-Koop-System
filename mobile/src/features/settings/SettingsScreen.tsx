import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useState } from 'react';
import { Text } from 'react-native-paper';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import { SignOutDialog } from '../collect/UnsentSignOut';
import { getOfflineStore } from '../../offline/store';
import type { AppStackParamList } from '../../navigation/types';
import { PushSettingsCard } from '../../push/PushSettingsCard';

type Props = NativeStackScreenProps<AppStackParamList, 'Settings'>;

const FAILED_MESSAGE =
  'Çıkış yapılamadı: sunucuya ya da telefonun güvenli deposuna ulaşılamadı. Tekrar deneyin.';

export default function SettingsScreen({ navigation }: Props) {
  const { signOut, me } = useAuth();
  const [confirm, setConfirm] = useState<'normal' | 'force' | null>(null);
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

  /** Zorla çıkış: gönderilmemiş kayıt yoksa hemen; varsa önce sayıyla uyarılır. */
  const requestForceExit = async () => {
    let unsent: number;
    try {
      const c = await (await getOfflineStore()).countUnsent(me?.userId);
      unsent = c.pending + c.problem;
    } catch {
      unsent = 0;
    }
    if (unsent > 0) setConfirm('force');
    else void doSignOut(true);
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
          <BigButton mode="outlined" disabled={busy} onPress={() => void requestForceExit()}>
            Yine de bu telefondan çık
          </BigButton>
        </>
      )}
      <PushSettingsCard />
      <BigButton mode="outlined" onPress={() => navigation.navigate('ChangePin')}>
        PIN değiştir
      </BigButton>
      <BigButton
        buttonColor="#B00020"
        loading={busy && !failed}
        disabled={busy}
        onPress={() => setConfirm('normal')}
      >
        Çıkış yap
      </BigButton>
      <SignOutDialog
        visible={confirm !== null}
        userId={me?.userId}
        title={confirm === 'force' ? 'Bu telefondan çıkılsın mı?' : 'Çıkış yapılsın mı?'}
        message={
          confirm === 'force'
            ? "Bu telefondaki oturum silinir ve tekrar girişte PIN'iniz gerekir. Sunucudaki oturum bir süre açık kalabilir."
            : "Çıkış yaparsanız bu telefon tanınmaz olur; tekrar girişte PIN'iniz gerekir."
        }
        confirmLabel="Evet, çıkış yap"
        onCancel={() => setConfirm(null)}
        onSendFirst={() => {
          setConfirm(null);
          navigation.navigate('CollectQueue');
        }}
        onConfirm={() => {
          const force = confirm === 'force';
          setConfirm(null);
          void doSignOut(force);
        }}
      />
    </Screen>
  );
}
