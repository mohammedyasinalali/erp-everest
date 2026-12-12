import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'

/** The document was archived (or removed) by someone else while it was open: say so and offer the way out. */
export default function GoneNotice() {
  const { t } = useTranslation()
  return (
    <p className="notice" role="alert">
      {t('library.errors.gone')} <Link to="/documents">{t('library.backToList')}</Link>
    </p>
  )
}
