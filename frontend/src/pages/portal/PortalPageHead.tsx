import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'

/** Breadcrumb + title + subtitle used by every portal page except home. */
export default function PortalPageHead({ title, subtitle }: { title: string; subtitle: string }) {
  const { t } = useTranslation()
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/portal">{t('portal.nav.home')}</Link>
        <span aria-hidden="true">›</span>
        <span>{title}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{title}</h1>
          <p>{subtitle}</p>
        </div>
      </div>
    </>
  )
}
