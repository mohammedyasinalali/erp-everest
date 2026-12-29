import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, type Permission } from '../../auth/types'
import QueryState from '../../components/QueryState'
import { api } from '../../lib/api'

interface AuditEntry {
  id: string
  at: string
  userId: string | null
  userName: string | null
  userPosition: string | null
  action: string
  entityType: string | null
  entityId: string | null
  details: Record<string, unknown> | null
  ipAddress: string | null
}

const actions = [
  'create',
  'update',
  'delete',
  'view',
  'download',
  'export',
  'print',
  'sign_in',
  'sign_in_failed',
  'sign_out',
  'two_factor_enabled',
  'two_factor_disabled',
  'two_factor_reset',
  'recovery_codes_renewed',
  'password_reset',
  'account_unlocked',
] as const

/** Records with their own page in the app, so a log line can link to what it's about. */
const pages: Record<string, { path: string; permission?: Permission }> = {
  Agent: { path: '/agents/' },
  Student: { path: '/students/' },
  Employee: { path: '/employees/' },
  Document: { path: '/documents/' },
  AgentDocument: { path: '/documents/agent/' },
  Application: { path: '/applications/' },
  StudentApplication: { path: '/applications/' },
  Partner: { path: '/partners/', permission: 'agreements.manage' },
  PartnerCommission: { path: '/commissions/', permission: 'commissions.manage' },
  Grant: { path: '/grants/', permission: 'grants.view' },
  Lead: { path: '/sales/', permission: 'leads.manage' },
  Obligation: { path: '/treasury/obligations/', permission: 'treasury.view' },
  CashLocation: { path: '/treasury/locations/', permission: 'treasury.view' },
  Payslip: { path: '/payroll/payslips/', permission: 'payroll.manage' },
  ManagementReport: { path: '/management/', permission: 'reports.view' },
}

/** For a change: the fields that changed, before → after. For the rest: the fields it mentions. */
function describe(entry: AuditEntry): string {
  if (!entry.details) return ''
  return Object.entries(entry.details)
    .map(([field, value]) =>
      entry.action === 'update' && Array.isArray(value) && value.length === 2
        ? `${field}: ${String(value[0] ?? '—')} → ${String(value[1] ?? '—')}`
        : `${field}: ${typeof value === 'object' && value !== null ? JSON.stringify(value) : String(value)}`,
    )
    .join(' · ')
}

/** The activity log (CEO and deputy): who added, changed, opened or downloaded what, and who signed in. */
export default function AuditPage() {
  const { t, i18n } = useTranslation()
  const user = useAuth().state.user
  const opens = (type: string | null) => {
    const page = type ? pages[type] : undefined
    return page && (!page.permission || can(user, page.permission)) ? page.path : null
  }
  const [action, setAction] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [page, setPage] = useState(1)

  const params = new URLSearchParams({ page: String(page) })
  if (action) params.set('action', action)
  if (from) params.set('from', from)
  if (to) params.set('to', to)
  const log = useQuery({
    queryKey: ['audit', action, from, to, page],
    queryFn: ({ signal }) => api.get<{ items: AuditEntry[]; hasMore: boolean }>(`/audit?${params.toString()}`, { signal }),
    placeholderData: keepPreviousData,
  })

  const time = new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('audit.title')}</h1>
          <p>{t('audit.subtitle')}</p>
        </div>
      </div>

      <section className="card">
        <div className="toolbar" style={{ display: 'flex', gap: 12, flexWrap: 'wrap', alignItems: 'end' }}>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.action')}</span>
            <select
              value={action}
              onChange={(e) => {
                setAction(e.target.value)
                setPage(1)
              }}
            >
              <option value="">{t('audit.allActions')}</option>
              {actions.map((a) => (
                <option key={a} value={a}>
                  {t(`audit.actions.${a}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.from')}</span>
            <input type="date" value={from} onChange={(e) => { setFrom(e.target.value); setPage(1) }} />
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.to')}</span>
            <input type="date" value={to} onChange={(e) => { setTo(e.target.value); setPage(1) }} />
          </label>
        </div>

        <QueryState query={log}>
          {({ items, hasMore }) => (
            <>
              {items.length === 0 ? (
                <p className="empty">{t('audit.none')}</p>
              ) : (
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('audit.cols.when')}</th>
                        <th>{t('audit.cols.who')}</th>
                        <th>{t('audit.cols.what')}</th>
                        <th>{t('audit.cols.record')}</th>
                        <th className="hide-sm">{t('audit.cols.details')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {items.map((e) => (
                        <tr key={e.id}>
                          <td>{time.format(new Date(e.at))}</td>
                          <td>
                            {e.userName ?? <span className="muted">{t('audit.system')}</span>}
                            {e.userPosition && (
                              <small className="muted" style={{ display: 'block' }}>
                                {t(`positions.${e.userPosition}`, { defaultValue: e.userPosition })}
                              </small>
                            )}
                          </td>
                          <td>{t(`audit.actions.${e.action}`, { defaultValue: e.action })}</td>
                          <td>
                            {e.entityType && t(`audit.types.${e.entityType}`, { defaultValue: e.entityType })}
                            {e.entityId && opens(e.entityType) && e.action !== 'delete' && (
                              <>
                                {' '}
                                <Link to={opens(e.entityType)! + e.entityId}>{t('audit.open')}</Link>
                              </>
                            )}
                          </td>
                          <td className="hide-sm" style={{ maxWidth: 420, overflowWrap: 'anywhere' }}>
                            <small>{describe(e)}</small>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <div style={{ display: 'flex', gap: 10, justifyContent: 'center', marginTop: 16 }}>
                <button type="button" className="btn sm" disabled={page === 1} onClick={() => setPage(page - 1)}>
                  {t('audit.newer')}
                </button>
                <button type="button" className="btn sm" disabled={!hasMore} onClick={() => setPage(page + 1)}>
                  {t('audit.older')}
                </button>
              </div>
            </>
          )}
        </QueryState>
      </section>
    </>
  )
}
