import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import Icon, { type IconName } from '../components/Icon'
import QueryState from '../components/QueryState'
import { useReviewLeave } from '../employees/api'
import { useTasksSummary } from '../tasks/api'
import { api, ApiError } from '../lib/api'
import { formatMoneyList, type Money } from '../lib/format'
import { iconFor, messageText, timeAgo } from '../notifications/text'
import styles from './HomePage.module.css'

type ReminderKind = 'LeaveRequest' | 'ReceiptToReview' | 'OverdueReceipts' | 'ContractEnding' | 'DocumentEnding'

interface Dashboard {
  agents: { active: number; missingReceipts: number; agentsWithMissingReceipts: number }
  employees: { active: number; awayToday: number } | null
  documents: { total: number; endingSoon: number }
  decisions: { receiptsToReview: number; leaveRequests: number; dueCommissions: number; commissionsDue: Money[] }
  reminders: { kind: ReminderKind; data: Record<string, string>; at: string | null; link: string; actionId: string | null }[]
}

/** "Good morning" before noon, "good evening" after, in Istanbul time. */
function greetingKey(): string {
  const hour = Number(new Intl.DateTimeFormat('en-GB', { hour: 'numeric', hour12: false, timeZone: 'Europe/Istanbul' }).format(new Date()))
  return hour < 12 ? 'home.morning' : 'home.evening'
}

/** The CEO / staff home page, following design/mockups/ceo-dashboard.html. */
export default function HomePage() {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const dashboard = useQuery({
    queryKey: ['dashboard'],
    queryFn: ({ signal }) => api.get<Dashboard>('/dashboard', { signal }),
    refetchInterval: 60_000,
    // Always fresh when coming back from a screen where something was handled.
    staleTime: 0,
  })
  const firstName = state.user?.fullName.split(' ')[0] ?? ''

  return (
    <QueryState query={dashboard}>
      {(d) => (
        <>
          {state.user?.handoverUntil && (
            <p className="notice" role="status">
              {t('departures.handoverBanner', {
                date: new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(state.user.handoverUntil)),
              })}
            </p>
          )}
          <Banner dashboard={d} />
          <div className="page-head">
            <div>
              <h1>{t(greetingKey(), { name: firstName })}</h1>
              <p>{t('home.subtitle')}</p>
            </div>
          </div>
          <Departments dashboard={d} />
          <div className={styles.grid}>
            <TasksCard />
            <Reminders dashboard={d} />
            <Decisions dashboard={d} />
          </div>
        </>
      )}
    </QueryState>
  )
}

function Banner({ dashboard: d }: { dashboard: Dashboard }) {
  const { t } = useTranslation()
  const parts = [
    d.agents.missingReceipts > 0 && t('home.banner.missing', { count: d.agents.missingReceipts }),
    d.decisions.receiptsToReview > 0 && t('home.banner.review', { count: d.decisions.receiptsToReview }),
    d.decisions.leaveRequests > 0 && t('home.banner.leave', { count: d.decisions.leaveRequests }),
  ].filter(Boolean) as string[]
  if (parts.length === 0) return null
  return (
    <div className={styles.banner} role="status">
      <Icon name="sparkle" />
      <span>{t('home.banner.text', { items: parts.join(t('home.banner.and')) })}</span>
    </div>
  )
}

function Departments({ dashboard: d }: { dashboard: Dashboard }) {
  const { t } = useTranslation()
  return (
    <section className="card">
      <div className={styles.cardHead}>
        <div>
          <h2>{t('home.departments.title')}</h2>
          <p>{t('home.departments.subtitle')}</p>
        </div>
      </div>
      <div className={styles.boxes}>
        <DeptBox
          to="/agents"
          icon="briefcase"
          label={t('nav.agents')}
          value={d.agents.active}
          note={
            d.agents.missingReceipts > 0 ? (
              <span className="pill warn">{t('home.departments.missing', { count: d.agents.missingReceipts })}</span>
            ) : (
              <span className="pill info">{t('agents.complete')}</span>
            )
          }
        />
        {d.employees && (
          <DeptBox
            to="/employees"
            icon="users"
            label={t('nav.employees')}
            value={d.employees.active}
            note={<span className="pill info">{t('home.departments.away', { count: d.employees.awayToday })}</span>}
          />
        )}
        <DeptBox
          to="/documents"
          icon="folder"
          label={t('nav.documents')}
          value={d.documents.total}
          note={
            d.documents.endingSoon > 0 ? (
              <span className="pill warn">{t('home.departments.ending', { count: d.documents.endingSoon })}</span>
            ) : (
              <span className="pill muted">{t('home.departments.noneEnding')}</span>
            )
          }
        />
      </div>
    </section>
  )
}

function DeptBox({ to, icon, label, value, note }: { to: string; icon: IconName; label: string; value: number; note: React.ReactNode }) {
  return (
    <Link to={to} className={styles.box}>
      <span className={styles.lbl}>
        <Icon name={icon} size={18} />
        {label}
      </span>
      <span className={styles.val}>{value}</span>
      {note}
    </Link>
  )
}

function Reminders({ dashboard: d }: { dashboard: Dashboard }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const review = useReviewLeave()
  const [error, setError] = useState<string | null>(null)

  return (
    <section className="card">
      <div className={styles.cardHead}>
        <div>
          <h2>{t('home.reminders.title')}</h2>
          <p>{t('home.reminders.subtitle')}</p>
        </div>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {d.reminders.length === 0 ? (
        <p className="empty">{t('home.reminders.none')}</p>
      ) : (
        <ul className={styles.notes}>
          {d.reminders.map((r, i) => {
            const { icon, tone } = iconFor(r.kind)
            return (
              <li key={`${r.kind}-${r.actionId ?? r.link}-${i}`} className={styles.note}>
                <span className={`${styles.ic} ${styles[tone]}`}>
                  <Icon name={icon} size={18} />
                </span>
                <div className={styles.noteText}>
                  <p>{messageText(t, r.kind, r.data, lang)}</p>
                  <small>
                    {r.at ? `${timeAgo(r.at, lang)} · ` : ''}
                    {t(`home.reminders.area.${r.kind}`)}
                  </small>
                </div>
                {r.kind === 'LeaveRequest' && r.actionId ? (
                  <button
                    type="button"
                    className="btn sm"
                    disabled={review.isPending}
                    onClick={() => {
                      setError(null)
                      review.mutate(
                        { id: r.actionId!, action: 'approve' },
                        {
                          onError: (err) =>
                            setError(
                              err instanceof ApiError && err.status === 409 ? t('leave.errors.alreadyReviewed') : t('common.saveError'),
                            ),
                        },
                      )
                    }}
                  >
                    {t('leave.approve')}
                  </button>
                ) : (
                  <Link to={r.link} className="btn sm">
                    {r.kind === 'ContractEnding' || r.kind === 'DocumentEnding' ? t('home.reminders.open') : t('receipts.view')}
                  </Link>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}

function Decisions({ dashboard: d }: { dashboard: Dashboard }) {
  const { t, i18n } = useTranslation()
  const rows = [
    { to: '/agents', icon: 'receipt' as IconName, label: t('home.decisions.receipts'), value: d.decisions.receiptsToReview },
    ...(d.employees
      ? [{ to: '/employees', icon: 'calendar' as IconName, label: t('home.decisions.leave'), value: d.decisions.leaveRequests }]
      : []),
    {
      to: '/agents',
      icon: 'coins' as IconName,
      label: t('home.decisions.commissions'),
      value: d.decisions.dueCommissions,
      extra: d.decisions.dueCommissions > 0 ? formatMoneyList(d.decisions.commissionsDue, i18n.language) : undefined,
    },
  ]
  return (
    <section className="card">
      <div className={styles.cardHead}>
        <div>
          <h2>{t('home.decisions.title')}</h2>
          <p>{t('home.decisions.subtitle')}</p>
        </div>
      </div>
      <ul className={styles.decisions}>
        {rows.map((row) => (
          <li key={row.label}>
            <Link to={row.to} className={styles.decision}>
              <span className={`${styles.ic} ${row.value > 0 ? styles.warn : styles.info}`}>
                <Icon name={row.icon} size={18} />
              </span>
              <span className={styles.noteText}>
                <span>{row.label}</span>
                {row.extra && <small>{row.extra}</small>}
              </span>
              <b className={row.value > 0 ? styles.count : styles.zero}>{row.value}</b>
            </Link>
          </li>
        ))}
      </ul>
    </section>
  )
}

/** "Task distribution", after the mockup: open count, overdue and awaiting approval, progress per department. */
function TasksCard() {
  const { t } = useTranslation()
  const summary = useTasksSummary()
  const s = summary.data
  return (
    <section className="card">
      <div className={styles.cardHead}>
        <div>
          <h2>{t('home.tasks.title')}</h2>
          <p>{t('home.tasks.open', { count: s?.open ?? 0 })}</p>
        </div>
        <Link to="/tasks?view=All" className="link-btn" style={{ marginInlineStart: 'auto' }}>
          {t('home.tasks.all')}
        </Link>
      </div>
      {s && (s.overdue > 0 || s.awaitingMyApproval > 0) && (
        <div className="filters" style={{ marginBottom: 18 }}>
          {s.overdue > 0 && (
            <Link to="/tasks?view=All&filter=Overdue" className="pill warn">
              {t('home.tasks.overdue', { count: s.overdue })}
            </Link>
          )}
          {s.awaitingMyApproval > 0 && (
            <Link to="/tasks?view=Created&filter=Awaiting" className="pill info">
              {t('home.tasks.awaiting', { count: s.awaitingMyApproval })}
            </Link>
          )}
        </div>
      )}
      {s && s.departments.length > 0 ? (
        <ul className="task-bars">
          {s.departments.map((d) => (
            <li key={d.department}>
              <div className="t">
                {t(`departments.${d.department}`)}
                <span>{t('home.tasks.progress', { done: d.done, total: d.total })}</span>
              </div>
              <div className="task-bar" role="progressbar" aria-valuemin={0} aria-valuemax={d.total} aria-valuenow={d.done} aria-label={t(`departments.${d.department}`)}>
                <i style={{ width: `${d.total ? Math.round((d.done / d.total) * 100) : 0}%` }} />
              </div>
            </li>
          ))}
        </ul>
      ) : (
        s && <p className="empty">{t('home.tasks.none')}</p>
      )}
      <Link to="/tasks?new=1" className="btn primary">
        + {t('tasks.add')}
      </Link>
    </section>
  )
}
