import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'

export default function NotFoundPage() {
  const { t } = useTranslation()
  return (
    <>
      <h1>{t('common.notFound')}</h1>
      <Link to="/" style={{ color: 'var(--blue)', fontWeight: 600 }}>
        {t('common.backHome')}
      </Link>
    </>
  )
}
