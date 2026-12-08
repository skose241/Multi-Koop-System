import { Button, Result, Spin } from 'antd';
import type { ReactNode } from 'react';
import { Link, Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';

function ConnectionProblem() {
  const { retryBootstrap } = useAuth();
  return (
    <Result
      status="warning"
      title="Bağlantı sorunu"
      subTitle="Sunucuya şu an ulaşılamıyor. Oturumunuz kapatılmadı; bağlantı gelince tekrar deneyin."
      extra={
        <Button type="primary" onClick={retryBootstrap}>
          Tekrar dene
        </Button>
      }
    />
  );
}

/** Giriş yapılmamışsa /giris'e yönlendirir; oturum geri alınırken bekler. */
export function RequireAuth() {
  const { status } = useAuth();
  const location = useLocation();
  if (status === 'loading') {
    return <Spin size="large" style={{ display: 'block', margin: '30vh auto' }} />;
  }
  if (status === 'unavailable') return <ConnectionProblem />;
  if (status === 'anonymous') {
    return <Navigate to="/giris" replace state={{ from: location.pathname }} />;
  }
  return <Outlet />;
}

/** Giriş yapılmış kullanıcıyı giriş sayfalarından panele yollar. */
export function RedirectIfAuthenticated() {
  const { status } = useAuth();
  if (status === 'loading') {
    return <Spin size="large" style={{ display: 'block', margin: '30vh auto' }} />;
  }
  if (status === 'authenticated') return <Navigate to="/" replace />;
  return <Outlet />;
}

/** Sayfayı izne göre korur (en az bir izin yeterli). Sunucu zaten zorlar; bu yalnızca arayüz. */
export function RequirePermissions({
  anyOf,
  children,
}: {
  anyOf: readonly string[];
  children: ReactNode;
}) {
  const { hasAnyPermission } = useAuth();
  if (!hasAnyPermission(anyOf)) {
    return (
      <Result
        status="403"
        title="Erişim yetkiniz yok"
        subTitle="Bu sayfayı görüntülemek için gerekli izne sahip değilsiniz."
        extra={
          <Link to="/">
            <Button type="primary">Ana sayfaya dön</Button>
          </Link>
        }
      />
    );
  }
  return <>{children}</>;
}
