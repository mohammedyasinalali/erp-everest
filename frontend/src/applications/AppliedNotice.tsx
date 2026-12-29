import { useTranslation } from 'react-i18next'

/** On the student's page right after applying: how many applications were sent. */
export default function AppliedNotice({ state }: { state: unknown }) {
  const { t } = useTranslation()
  const applied = (state as { applied?: number } | null)?.applied
  if (!applied) return null
  return (
    <p className="notice good" role="status">
      {t('applications.register.applied', { count: applied })}
    </p>
  )
}
