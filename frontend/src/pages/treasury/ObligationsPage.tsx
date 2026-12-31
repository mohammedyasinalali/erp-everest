import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatDate, formatMoney } from '../../lib/format'
import { useObligations, useTreasury } from '../../treasury/api'
import { directions, obligationKinds, type ObligationRow, type ObligationTotal } from '../../treasury/types'
import ObligationDialog from './ObligationDialog'

/**
 * What people owe the company and what it owes them, with open advances both ways (R07-03, R07-04): what's left on
 * each, by currency, and which are late.
 */
export default function ObligationsPage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const user = state.user
  const [direction, setDirection] = useState('')
  const [kind, setKind] = useState('')
  const [all, setAll] = useState(false)
  const [adding, setAdding] = useState(false)
  const query = useObligations({ direction, kind, all })
  const treasury = useTreasury().data
  const today = treasury?.today

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('treasury.obligations.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('treasury.obligations.title')}</h1>
          <p>{t('treasury.obligations.subtitle')}</p>
        </div>
        <div className="actions">
          {can(user, 'treasury.record') && today && (
            <button type="button" className="btn primary" onClick={() => setAdding(true)}>
              {t('treasury.obligations.add')}
            </button>
          )}
        </div>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.direction')}</span>
          <select value={direction} onChange={(e) => setDirection(e.target.value)}>
            <option value="">{t('treasury.obligations.everyone')}</option>
            {directions.map((d) => (
              <option key={d} value={d}>
                {t(`treasury.directions.${d}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('treasury.obligations.kind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value)}>
            <option value="">{t('treasury.obligations.everyKind')}</option>
            {obligationKinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.obligationKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
        <div className="checks">
          <label>
            <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
            {t('treasury.obligations.showSettled')}
          </label>
        </div>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <Totals totals={v.totals} />
            <section className="card" aria-labelledby="o-list">
              <h2 id="o-list">{t('treasury.obligations.list')}</h2>
              <ObligationTable rows={v.items} empty={t('treasury.obligations.none')} />
            </section>
          </>
        )}
      </QueryState>
      {adding && today && (
        <ObligationDialog open onClose={() => setAdding(false)} today={today} canBackdate={can(user, 'treasury.supervise')}
          booksOpenedOn={treasury?.booksOpenedOn ?? null} />
      )}
    </>
  )
}

/** What's open, per direction, kind and currency. Owed to the company is never added to what it owes. */
export function Totals({ totals }: { totals: ObligationTotal[] }) {
  const { t, i18n } = useTranslation()
  if (totals.length === 0) return null
  return (
    <div className="boxes">
      {totals.map((x) => (
        <StatBox
          key={`${x.direction}-${x.kind}-${x.currency}`}
          label={`${t(`treasury.directions.${x.direction}`)} · ${t(`treasury.obligationKinds.${x.kind}`)}`}
          value={formatMoney({ amount: x.balance, currency: x.currency }, i18n.language)}
          alert={x.overdue > 0}
          note={
            <small className="muted">
              {t('treasury.obligations.count', { count: x.count })}
              {x.overdue > 0 && ` · ${t('treasury.obligations.late', { count: x.overdue })}`}
            </small>
          }
        />
      ))}
    </div>
  )
}

const pill: Record<ObligationRow['status'], string> = { Open: 'pill warn', Settled: 'pill ok', Cancelled: 'pill muted' }

export function ObligationTable({ rows, empty }: { rows: ObligationRow[]; empty: string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  if (rows.length === 0) return <p className="empty">{empty}</p>
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('treasury.obligations.party')}</th>
            <th>{t('treasury.obligations.what')}</th>
            <th>{t('treasury.obligations.amount')}</th>
            <th>{t('treasury.obligations.left')}</th>
            <th>{t('treasury.obligations.dueOn')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((o) => (
            <tr key={o.id}>
              <td>
                <Link to={`/treasury/obligations/${o.id}`}>{o.partyName}</Link>
                <div>
                  <small className="muted">{t(`treasury.partyKinds.${o.partyKind}`)}</small>
                </div>
              </td>
              <td>
                <strong>
                  {t(`treasury.directions.${o.direction}`)} · {t(`treasury.obligationKinds.${o.kind}`)}
                </strong>
                <div>
                  <small className="muted">
                    {o.originKind === 'PersonalFunding' ? t('treasury.kinds.PersonalFunding') : o.reason}
                  </small>
                </div>
              </td>
              <td dir="ltr">{formatMoney({ amount: o.amount, currency: o.currency }, lang)}</td>
              <td>
                <span dir="ltr">{formatMoney({ amount: o.balance, currency: o.currency }, lang)}</span>{' '}
                <span className={pill[o.status]}>{t(`treasury.obligationStatuses.${o.status}`)}</span>
              </td>
              <td>
                {o.dueOn ? formatDate(o.dueOn, lang, { withYear: true }) : '—'}
                {o.daysOverdue !== null && (
                  <div>
                    <small className="pill warn">{t('treasury.obligations.overdue', { count: o.daysOverdue })}</small>
                  </div>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
