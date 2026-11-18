import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'

/** Shows a loading line or an error with retry until the data is there. */
export default function QueryState<T>({
  query,
  children,
}: {
  query: { data: T | undefined; isError: boolean; refetch: () => unknown }
  children: (data: T) => ReactNode
}) {
  const { t } = useTranslation()
  if (query.data !== undefined) return <>{children(query.data)}</>
  if (query.isError) {
    return (
      <p className="empty" role="alert">
        {t('common.loadError')}{' '}
        <button type="button" className="link-btn" onClick={() => void query.refetch()}>
          {t('common.retry')}
        </button>
      </p>
    )
  }
  return <p className="empty">{t('common.loading')}</p>
}
