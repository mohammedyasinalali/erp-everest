import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { apiGet } from '../lib/api'

type ApiState = 'checking' | 'ok' | 'down'

export default function HomePage() {
  const { t } = useTranslation()
  const [api, setApi] = useState<ApiState>('checking')

  useEffect(() => {
    const controller = new AbortController()
    apiGet('/health/ready', { signal: controller.signal })
      .then((res) => setApi(res.ok ? 'ok' : 'down'))
      .catch((err: unknown) => {
        if (!controller.signal.aborted) setApi('down')
        return err
      })
    return () => controller.abort()
  }, [])

  const label = { checking: t('home.apiChecking'), ok: t('home.apiOk'), down: t('home.apiDown') }[api]

  return (
    <>
      <h1>{t('home.title')}</h1>
      <p className="muted">{t('home.subtitle')}</p>
      <section className="card">
        <h2>{t('home.apiStatus')}</h2>
        <p style={{ margin: 0, color: api === 'ok' ? 'var(--green)' : api === 'down' ? 'var(--orange)' : undefined }}>
          {label}
        </p>
      </section>
    </>
  )
}
