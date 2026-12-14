import { useTranslation } from 'react-i18next'
import { formatDate } from '../lib/format'
import type { LeaveRow, LeaveStatus, LeaveStep } from './types'

const statusClass: Record<LeaveStatus, string> = {
  Pending: 'pill warn',
  Approved: 'pill ok',
  Rejected: 'pill rejected',
  Cancelled: 'pill muted',
}

/** A pending request says whose step it's at: "waiting for the manager". */
export function LeaveStatusPill({ status, step }: { status: LeaveStatus; step?: LeaveStep | null }) {
  const { t } = useTranslation()
  return (
    <span className={statusClass[status]}>
      {status === 'Pending' && step ? t(`leave.waitingFor.${step}`) : t(`leave.status.${status}`)}
    </span>
  )
}

/** Who already approved the earlier steps: "Manager: Sara · Deputy: Mahmoud". */
export function LeaveTrail({ manager, deputy }: { manager?: string | null; deputy?: string | null }) {
  const { t } = useTranslation()
  const parts = [
    manager && t('leave.approvedStep.Manager', { name: manager }),
    deputy && t('leave.approvedStep.Deputy', { name: deputy }),
  ].filter(Boolean)
  if (parts.length === 0) return null
  return (
    <small className="muted" style={{ display: 'block', marginTop: 4 }}>
      {parts.join(' · ')}
    </small>
  )
}

/** "16 – 18 تشرين الثاني" (month once when it's the same), or a single day. */
export function LeaveDates({ from, to }: { from: string; to: string }) {
  const { i18n } = useTranslation()
  const lang = i18n.language
  if (from === to) return <>{formatDate(from, lang)}</>
  const sameMonth = from.slice(0, 7) === to.slice(0, 7)
  return <>{sameMonth ? `${Number(from.slice(8, 10))} – ${formatDate(to, lang)}` : `${formatDate(from, lang)} – ${formatDate(to, lang)}`}</>
}

/** The leave history table, used on the employee profile and on "my leave". */
export function LeaveTable({
  rows,
  actions,
}: {
  rows: LeaveRow[]
  actions?: (row: LeaveRow) => React.ReactNode
}) {
  const { t } = useTranslation()
  if (rows.length === 0) return <p className="empty">{t('leave.none')}</p>
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('leave.cols.type')}</th>
            <th>{t('leave.cols.dates')}</th>
            <th>{t('leave.cols.days')}</th>
            <th>{t('leave.cols.status')}</th>
            <th className="hide-sm">{t('leave.cols.note')}</th>
            {actions && (
              <th>
                <span className="sr-only">{t('common.actions')}</span>
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td>{t(`leave.types.${r.type}`)}</td>
              <td>
                <LeaveDates from={r.startsOn} to={r.endsOn} />
              </td>
              <td>{t('leave.days', { count: r.workingDays })}</td>
              <td>
                <LeaveStatusPill status={r.status} step={r.step} />
                <LeaveTrail manager={r.managerApprovedBy} deputy={r.deputyApprovedBy} />
                {r.reviewedBy && (
                  <small className="muted" style={{ display: 'block', marginTop: 4 }}>
                    {r.reviewedBy}
                  </small>
                )}
              </td>
              <td className="hide-sm muted">{r.reviewNote ?? r.reason ?? '—'}</td>
              {actions && <td className="act">{actions(r)}</td>}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
