import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import QueryState from '../components/QueryState'
import { api } from '../lib/api'

interface BackupRunRow {
  id: string
  kind: 'Backup' | 'RestoreTest' | 'OffsiteCopy'
  startedAt: string
  finishedAt: string
  succeeded: boolean
  fileName: string | null
  detail: string | null
}

export interface BackupStatus {
  lastGoodBackupAt: string | null
  lastGoodRestoreTestAt: string | null
  backupLate: boolean
  restoreTestLate: boolean
  lastGoodOffsiteAt: string | null
  offsiteLate: boolean
  recent: BackupRunRow[]
}

/** What to warn about. With no backup at all, the other two follow from it and aren't said again. */
function warnings(s: BackupStatus): string[] {
  if (s.backupLate) return ['backups.backupLate']
  return [...(s.restoreTestLate ? ['backups.testLate'] : []), ...(s.offsiteLate ? ['backups.offsiteLate'] : [])]
}

/**
 * When the daily backup, its restore test and its copy off the server last succeeded (R10-04). The restore test puts
 * the backup back in a separate database and checks it there; the live data is never replaced. The copy off the
 * server is encrypted before it leaves, and is what remains if the server is lost.
 */
export default function BackupsCard() {
  const { t, i18n } = useTranslation()
  const status = useQuery({
    queryKey: ['system', 'backups'],
    queryFn: ({ signal }) => api.get<BackupStatus>('/system/backups', { signal }),
  })
  const when = (iso: string) => new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))

  return (
    <section className="card" aria-labelledby="settings-backups">
      <h2 id="settings-backups">{t('backups.title')}</h2>
      <p className="muted">{t('backups.hint')}</p>
      <QueryState query={status}>
        {(s) => (
          <>
            {warnings(s).map((key) => (
              <p key={key} className="notice" role="alert">
                {t(key)}
              </p>
            ))}
            <dl>
              <dt>{t('backups.lastBackup')}</dt>
              <dd>
                <span className={`pill ${s.backupLate ? 'rejected' : 'ok'}`}>
                  {s.lastGoodBackupAt ? when(s.lastGoodBackupAt) : t('backups.never')}
                </span>
              </dd>
              <dt>{t('backups.lastTest')}</dt>
              <dd>
                <span className={`pill ${s.restoreTestLate ? 'rejected' : 'ok'}`}>
                  {s.lastGoodRestoreTestAt ? when(s.lastGoodRestoreTestAt) : t('backups.never')}
                </span>
              </dd>
              <dt>{t('backups.lastOffsite')}</dt>
              <dd>
                <span className={`pill ${s.offsiteLate ? 'rejected' : 'ok'}`}>
                  {s.lastGoodOffsiteAt ? when(s.lastGoodOffsiteAt) : t('backups.never')}
                </span>
              </dd>
            </dl>
            {s.recent.length > 0 && (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('backups.when')}</th>
                      <th>{t('backups.kind')}</th>
                      <th>{t('backups.result')}</th>
                      <th>{t('backups.detail')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {s.recent.map((r) => (
                      <tr key={r.id}>
                        <td>{when(r.finishedAt)}</td>
                        <td>{t(`backups.kinds.${r.kind}`)}</td>
                        <td>
                          <span className={`pill ${r.succeeded ? 'ok' : 'rejected'}`}>
                            {t(r.succeeded ? 'backups.ok' : 'backups.failed')}
                          </span>
                        </td>
                        <td dir="ltr">
                          <bdi>{r.detail ?? r.fileName ?? '—'}</bdi>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </QueryState>
    </section>
  )
}
