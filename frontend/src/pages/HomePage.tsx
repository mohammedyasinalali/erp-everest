import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { api } from '../lib/api'

type ServerState = 'checking' | 'ok' | 'down'

export default function HomePage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const [server, setServer] = useState<ServerState>('checking')

  useEffect(() => {
    const controller = new AbortController()
    api
      .get('/health/ready', { signal: controller.signal })
      .then(() => setServer('ok'))
      .catch(() => {
        if (!controller.signal.aborted) setServer('down')
      })
    return () => controller.abort()
  }, [])

  const label = { checking: t('home.apiChecking'), ok: t('home.apiOk'), down: t('home.apiDown') }[server]
  const color = server === 'ok' ? 'var(--green)' : server === 'down' ? 'var(--orange)' : undefined

  return (
    <>
      <h1>{t('home.greeting', { name: state.user?.fullName ?? '' })}</h1>
      <p className="muted">{t('home.subtitle')}</p>
      <section className="card">
        <h2>{t('home.apiStatus')}</h2>
        <p style={{ margin: 0, color }}>{label}</p>
      </section>
    </>
  )
}
