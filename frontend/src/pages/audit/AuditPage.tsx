import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, type CurrentUser, type Permission } from '../../auth/types'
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

/** An account the log can be narrowed to: an employee's, or an agent's portal account. */
interface AuditAccount {
  id: string
  name: string
  position: string | null
  agent: boolean
  active: boolean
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

/** What the log is narrowed by, kept in the page's address so a view of it can be opened again. */
const filters = ['action', 'userId', 'entityType', 'entityId', 'from', 'to'] as const
type Filter = Record<(typeof filters)[number], string>

type Line = Pick<AuditEntry, 'action' | 'entityType' | 'entityId'>

interface Page {
  path: string
  permission?: Permission
  /** Behind the employees' pages, which only the management opens. */
  management?: boolean
  /**
   * The lines whose id is the page's own. A view is logged under the page's key (an employee, a month, a day), while a
   * change to the record of the same name carries that record's id, which opens nothing.
   */
  only?: (line: Line) => boolean
}

/**
 * A record the log writes under two names: its own when it is saved, its page's when it is opened or taken. To whoever
 * reads the log it is one kind, and either name asks for the lines of both.
 */
const sameRecord: Record<string, string> = { StudentApplication: 'Application', StoredFile: 'File' }
const kindOf = (type: string) => sameRecord[type] ?? type

/** Records with their own page in the app, so a log line can link to what it's about: the path, then the record's id. */
const pages: Record<string, Page> = {
  Agent: { path: '/agents/' },
  Student: { path: '/students/' },
  Employee: { path: '/employees/', management: true },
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
  PayContract: { path: '/payroll/employees/', permission: 'payroll.manage', only: (line) => line.action === 'view' },
  PayrollMonth: { path: '/payroll?month=', permission: 'payroll.manage', only: (line) => /^\d{4}-\d{2}$/.test(line.entityId ?? '') },
  Attendance: { path: '/attendance/employees/', management: true },
  ManagementReport: { path: '/management/', permission: 'reports.view' },
  DailyReport: { path: '/reports/', permission: 'reports.view', only: (line) => /^\d{4}-\d{2}-\d{2}$/.test(line.entityId ?? '') },
}

/** Screens of many records: a line about one has no record of its own and opens the screen. */
const screens: Record<string, Page> = {
  ManagementReport: { path: '/management', permission: 'reports.view' },
  Treasury: { path: '/treasury', permission: 'treasury.view' },
  FounderAccount: { path: '/treasury/founder', permission: 'founder.account' },
}

/** Where a line's record opens, for a reader who may open it. Nothing for a record that was deleted. */
function pageOf(line: Line, user: CurrentUser | null): string | null {
  if (!line.entityType || line.action === 'delete') return null
  const page = line.entityId ? pages[line.entityType] : screens[line.entityType]
  if (!page || (page.only && !page.only(line))) return null
  if ((page.permission && !can(user, page.permission)) || (page.management && user?.role !== 'Admin')) return null
  return page.path + (line.entityId ?? '')
}

/** The record's name as it was when the line was written: a download's line carries it. */
function labelOf(entry: AuditEntry): string | null {
  const label = entry.action === 'download' ? entry.details?.label : null
  return typeof label === 'string' ? label : null
}

/**
 * For a change: the fields that changed, before → after. For the rest: the fields it mentions. A download's line
 * leaves out the record's name, which stands beside its kind, and the stored file's id, which is there for tracing
 * and says nothing to a reader.
 */
function describe(entry: AuditEntry): string {
  if (!entry.details) return ''
  return Object.entries(entry.details)
    .filter(([field]) => entry.action !== 'download' || (field !== 'label' && field !== 'fileId'))
    .map(([field, value]) =>
      entry.action === 'update' && Array.isArray(value) && value.length === 2
        ? `${field}: ${String(value[0] ?? '—')} → ${String(value[1] ?? '—')}`
        : `${field}: ${typeof value === 'object' && value !== null ? JSON.stringify(value) : String(value)}`,
    )
    .join(' · ')
}

/**
 * The activity log (CEO and deputy): who added, changed, opened or downloaded what, and who signed in. Narrowed by
 * what was done, by the account, by the record and by the days (R10-03).
 */
export default function AuditPage() {
  const { t, i18n } = useTranslation()
  const user = useAuth().state.user
  const [params, setParams] = useSearchParams()
  const filter = Object.fromEntries(filters.map((key) => [key, params.get(key) ?? ''])) as Filter
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)

  /** Another filter starts again from the newest lines. */
  const show = (change: Partial<Filter>, at = 1) => {
    const next = new URLSearchParams()
    for (const [key, value] of Object.entries({ ...filter, ...change })) if (value) next.set(key, value)
    if (at > 1) next.set('page', String(at))
    setParams(next, { replace: true })
  }

  const query = new URLSearchParams({ page: String(page) })
  for (const key of filters) if (filter[key]) query.set(key, filter[key])
  const log = useQuery({
    queryKey: ['audit', query.toString()],
    queryFn: ({ signal }) => api.get<{ items: AuditEntry[]; hasMore: boolean }>(`/audit?${query.toString()}`, { signal }),
    placeholderData: keepPreviousData,
  })
  const accounts = useQuery({
    queryKey: ['audit', 'accounts'],
    queryFn: ({ signal }) => api.get<AuditAccount[]>('/audit/accounts', { signal }),
    staleTime: 5 * 60 * 1000,
  })

  const time = new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' })
  const typeName = (type: string) => t(`audit.types.${type}`, { defaultValue: type })
  const types = Object.keys(t('audit.types', { returnObjects: true }) as Record<string, string>)
    .filter((type) => !(type in sameRecord))
    .map((type) => ({ type, name: typeName(type) }))
    .sort((a, b) => a.name.localeCompare(b.name, i18n.language))
  const account = (a: AuditAccount) => (
    <option key={a.id} value={a.id}>
      {a.active ? a.name : t('audit.stopped', { name: a.name })}
    </option>
  )
  const known = accounts.data ?? []
  const oneRecord = !!filter.entityType && !!filter.entityId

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
            <select value={filter.action} onChange={(e) => show({ action: e.target.value })}>
              <option value="">{t('audit.allActions')}</option>
              {actions.map((a) => (
                <option key={a} value={a}>
                  {t(`audit.actions.${a}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.account')}</span>
            <select value={filter.userId} onChange={(e) => show({ userId: e.target.value })}>
              <option value="">{t('audit.allAccounts')}</option>
              {/* An account from the address that the list doesn't hold still shows as chosen. */}
              {filter.userId && !known.some((a) => a.id === filter.userId) && <option value={filter.userId}>{filter.userId}</option>}
              <optgroup label={t('audit.employees')}>{known.filter((a) => !a.agent).map(account)}</optgroup>
              {known.some((a) => a.agent) && <optgroup label={t('audit.agentAccounts')}>{known.filter((a) => a.agent).map(account)}</optgroup>}
            </select>
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.recordType')}</span>
            {/* Another kind of record can't be the same record. */}
            <select value={kindOf(filter.entityType)} onChange={(e) => show({ entityType: e.target.value, entityId: '' })}>
              <option value="">{t('audit.allTypes')}</option>
              {types.map(({ type, name }) => (
                <option key={type} value={type}>
                  {name}
                </option>
              ))}
            </select>
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.from')}</span>
            <input type="date" value={filter.from} onChange={(e) => show({ from: e.target.value })} />
          </label>
          <label className="field" style={{ margin: 0 }}>
            <span>{t('audit.to')}</span>
            <input type="date" value={filter.to} onChange={(e) => show({ to: e.target.value })} />
          </label>
        </div>
        {oneRecord && (
          <p className="muted">
            {t('audit.oneRecord', { type: typeName(filter.entityType) })}{' '}
            <button type="button" className="link-btn" onClick={() => show({ entityType: '', entityId: '' })}>
              {t('audit.allRecords')}
            </button>
          </p>
        )}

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
                      {items.map((e) => {
                        const opens = pageOf(e, user)
                        const label = labelOf(e)
                        return (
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
                              {e.entityType && typeName(e.entityType)}
                              {label && <span style={{ overflowWrap: 'anywhere' }}>{` · ${label}`}</span>}
                              {opens && (
                                <>
                                  {' '}
                                  <Link to={opens}>{t('audit.open')}</Link>
                                </>
                              )}
                              {e.entityType && e.entityId && !oneRecord && (
                                <>
                                  {' '}
                                  <button type="button" className="link-btn" onClick={() => show({ entityType: kindOf(e.entityType!), entityId: e.entityId! })}>
                                    {t('audit.itsLines')}
                                  </button>
                                </>
                              )}
                            </td>
                            <td className="hide-sm" style={{ maxWidth: 420, overflowWrap: 'anywhere' }}>
                              <small>{describe(e)}</small>
                            </td>
                          </tr>
                        )
                      })}
                    </tbody>
                  </table>
                </div>
              )}
              <div style={{ display: 'flex', gap: 10, justifyContent: 'center', marginTop: 16 }}>
                <button type="button" className="btn sm" disabled={page === 1} onClick={() => show({}, page - 1)}>
                  {t('audit.newer')}
                </button>
                <button type="button" className="btn sm" disabled={!hasMore} onClick={() => show({}, page + 1)}>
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
