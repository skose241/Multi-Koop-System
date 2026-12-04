import { Button, Result } from 'antd';
import { Link } from 'react-router-dom';

export default function NotFoundPage() {
  return (
    <Result
      status="404"
      title="Sayfa bulunamadı"
      subTitle="Aradığınız sayfa mevcut değil veya taşınmış olabilir."
      extra={
        <Link to="/">
          <Button type="primary">Ana sayfaya dön</Button>
        </Link>
      }
    />
  );
}
