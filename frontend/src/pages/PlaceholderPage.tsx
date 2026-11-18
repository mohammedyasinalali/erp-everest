import { useTranslation } from 'react-i18next'

export default function PlaceholderPage({ titleKey }: { titleKey: string }) {
  const { t } = useTranslation()
  return (
    <>
      <h1>{t(titleKey)}</h1>
      <p className="muted">{t('placeholder.underConstruction')}</p>
    </>
  )
}
