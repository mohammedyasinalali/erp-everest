import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Form, { FormAlert, type FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, type Currency } from '../../lib/format'
import { useCloseBooks, useResolveCount, useSaveSpending, useTreasury } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import type { CountRow, LiquidityLine, SpendingView, TreasuryOverview } from '../../treasury/types'
import LocationDialog from './LocationDialog'
import MovementDialog from './MovementDialog'
import Movements from './Movements'
import { Totals } from './ObligationsPage'

/**
 * The treasury (R07, R08-03): liquidity against the approved spending, every location with its balance and today's
 * count, money on its way or waiting for approval, movements still missing proof, and count differences to look into.
 */
export default function TreasuryPage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const user = state.user
  const query = useTreasury()
  const [adding, setAdding] = useState(false)
  const [recording, setRecording] = useState(false)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('treasury.title')}</h1>
          <p>{t('treasury.subtitle')}</p>
        </div>
        <div className="actions">
          <Link to="/treasury/obligations" className="btn">
            {t('treasury.obligations.title')}
          </Link>
          <Link to="/treasury/budgets" className="btn">
            {t('budgets.title')}
          </Link>
          <Link to="/treasury/assets" className="btn">
            {t('assets.title')}
          </Link>
          {can(user, 'founder.account') && (
            <Link to="/treasury/founder" className="btn">
              {t('founder.title')}
            </Link>
          )}
          {can(user, 'treasury.supervise') && (
            <button type="button" className="btn" onClick={() => setAdding(true)}>
              {t('treasury.location.add')}
            </button>
          )}
          {can(user, 'treasury.record') && (
            <button type="button" className="btn primary" onClick={() => setRecording(true)}>
              {t('treasury.record.title')}
            </button>
          )}
        </div>
      </div>
      <QueryState query={query}>
        {(o) => (
          <>
            <Overview o={o} />
            {adding && <LocationDialog open onClose={() => setAdding(false)} today={o.today} />}
            {recording && (
              <MovementDialog open onClose={() => setRecording(false)} locations={o.locations} today={o.today}
                canBackdate={can(user, 'treasury.supervise')} />
            )}
          </>
        )}
      </QueryState>
    </>
  )
}

function Overview({ o }: { o: TreasuryOverview }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const user = state.user
  const rights = {
    holds: o.locations.filter((l) => l.holderId === user?.id).map((l) => l.id),
    me: user?.id ?? '',
    supervise: can(user, 'treasury.supervise'),
    record: can(user, 'treasury.record'),
  }
  const notCounted = o.locations.filter((l) => !l.closedOn && !l.countedToday)

  return (
    <>
      <section className="card" aria-labelledby="t-liquidity">
        <h2 id="t-liquidity">{t('treasury.liquidity.title')}</h2>
        {o.liquidity.length === 0 ? (
          <p className="empty">{t('treasury.liquidity.none')}</p>
        ) : (
          <div className="boxes">
            {o.liquidity.map((l) => (
              <LiquidityBox key={l.currency} line={l} />
            ))}
          </div>
        )}
        {can(user, 'treasury.govern') ? (
          <SpendingForm key={o.spending?.version ?? 0} spending={o.spending} />
        ) : (
          o.spending && <p className="muted">{t('treasury.spending.version', { version: o.spending.version, by: o.spending.setBy ?? '' })}</p>
        )}
      </section>

      <section className="card" aria-labelledby="t-locations">
        <h2 id="t-locations">{t('treasury.locations.title')}</h2>
        {notCounted.length > 0 && (
          <p className="notice">{t('treasury.locations.notCounted', { count: notCounted.length, names: notCounted.map((l) => l.name).join('، ') })}</p>
        )}
        {o.locations.length === 0 ? (
          <p className="empty">{t('treasury.locations.none')}</p>
        ) : (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('treasury.location.name')}</th>
                  <th>{t('treasury.location.holder')}</th>
                  <th>{t('treasury.locations.balance')}</th>
                  <th>{t('treasury.locations.onTheWay')}</th>
                  <th>{t('treasury.locations.count')}</th>
                </tr>
              </thead>
              <tbody>
                {o.locations.map((l) => (
                  <tr key={l.id} className={l.closedOn ? 'muted' : undefined}>
                    <td>
                      <Link to={`/treasury/locations/${l.id}`}>{l.name}</Link>
                      <div>
                        <small className="muted">
                          {t(`treasury.locationKinds.${l.kind}`)}
                          {l.closedOn && ` · ${t('treasury.locations.closed')}`}
                        </small>
                      </div>
                    </td>
                    <td>{l.holder}</td>
                    <td dir="ltr">{formatMoney({ amount: l.balance, currency: l.currency }, lang)}</td>
                    <td dir="ltr">
                      {l.incoming > 0 && `+${formatMoney({ amount: l.incoming, currency: l.currency }, lang)}`}
                      {l.sending > 0 && ` −${formatMoney({ amount: l.sending, currency: l.currency }, lang)}`}
                    </td>
                    <td>
                      {l.lastCount === null ? (
                        <span className="muted">—</span>
                      ) : (
                        <>
                          <span className={l.lastCount.difference === 0 ? 'pill ok' : 'pill warn'}>
                            {l.lastCount.difference === 0
                              ? t('treasury.counts.matched')
                              : t('treasury.counts.difference', { money: formatMoney({ amount: l.lastCount.difference, currency: l.currency }, lang) })}
                          </span>
                          <div>
                            <small className="muted">{formatDate(l.lastCount.countedOn, lang)}</small>
                          </div>
                        </>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="card" aria-labelledby="t-obligations">
        <h2 id="t-obligations">
          <Link to="/treasury/obligations">{t('treasury.obligations.title')}</Link>
        </h2>
        {o.obligations.length === 0 ? <p className="empty">{t('treasury.obligations.none')}</p> : <Totals totals={o.obligations} />}
        <p className="muted">{t('treasury.obligations.apart')}</p>
      </section>

      <section className="card" aria-labelledby="t-waiting">
        <h2 id="t-waiting">{t('treasury.waiting')}</h2>
        <Movements rows={o.waiting} rights={rights} empty={t('treasury.nothingWaiting')} />
      </section>

      {o.freePayments && o.freePayments.length > 0 && (
        <section className="card" aria-labelledby="t-free">
          <h2 id="t-free">{t('treasury.freePayments.title')}</h2>
          <p className="muted">{t('treasury.freePayments.hint')}</p>
          <Movements rows={o.freePayments} rights={rights} empty="" today={o.today} />
        </section>
      )}

      {o.openDifferences.length > 0 && (
        <section className="card" aria-labelledby="t-differences">
          <h2 id="t-differences">{t('treasury.counts.open')}</h2>
          <Differences rows={o.openDifferences} canResolve={rights.supervise} />
        </section>
      )}

      {o.needsEvidence.length > 0 && (
        <section className="card" aria-labelledby="t-proof">
          <h2 id="t-proof">{t('treasury.needsProof')}</h2>
          <Movements rows={o.needsEvidence} rights={rights} empty="" />
        </section>
      )}

      <section className="card" aria-labelledby="t-flows">
        <h2 id="t-flows">{t('treasury.flows.title', { from: formatDate(o.flowsFrom, lang) })}</h2>
        {o.flows.length === 0 ? (
          <p className="empty">{t('treasury.flows.none')}</p>
        ) : (
          <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 6 }}>
            {o.flows.map((f) => (
              <li key={f.currency}>
                {t('treasury.flows.line', {
                  in: formatMoney({ amount: f.in, currency: f.currency }, lang),
                  out: formatMoney({ amount: f.out, currency: f.currency }, lang),
                })}
              </li>
            ))}
          </ul>
        )}
        <p className="muted">{t('treasury.flows.note')}</p>
      </section>

      <CloseBooks closedThrough={o.closedThrough} today={o.today} />
    </>
  )
}

function LiquidityBox({ line }: { line: LiquidityLine }) {
  const { t, i18n } = useTranslation()
  const money = (amount: number) => formatMoney({ amount, currency: line.currency }, i18n.language)
  return (
    <StatBox
      label={t('treasury.liquidity.available', { currency: line.currency })}
      value={money(line.available)}
      alert={line.warning}
      note={
        <small className="muted">
          {line.months === null ? t('treasury.liquidity.noSpending') : t('treasury.liquidity.months', { months: line.months })}
          {line.warning && ` · ${t('treasury.liquidity.warning')}`}
          {line.spendingFromBudgets && ` · ${t('budgets.fromBudgets')}`}
          {(line.inTransit > 0 || line.heldForOthers > 0) &&
            ` · ${t('treasury.liquidity.apart', { inTransit: money(line.inTransit), others: money(line.heldForOthers) })}`}
        </small>
      }
    />
  )
}

function SpendingForm({ spending }: { spending: SpendingView | null }) {
  const { t } = useTranslation()
  const save = useSaveSpending()
  const [values, setValues] = useState<Record<Currency, string>>({
    USD: spending?.monthly.USD?.toString() ?? '',
    EUR: spending?.monthly.EUR?.toString() ?? '',
    TRY: spending?.monthly.TRY?.toString() ?? '',
  })
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const filled = currencies.filter((c) => values[c].trim())
  return (
    <Form
      ownAlert
      check={() => Object.fromEntries(filled.map((c) => [`monthly.${c}`, parseAmount(values[c]) === null && t('form.amount')]))}
      problem={problem}
      onSubmit={() => {
        setProblem(null)
        const monthly: Partial<Record<Currency, number>> = Object.fromEntries(filled.map((c) => [c, parseAmount(values[c])]))
        save.mutate(monthly, { onError: (e) => setProblem(treasuryRefusal(e, t)) })
      }}
    >
      <h3>{t('treasury.spending.title')}</h3>
      <FormAlert />
      <div className="toolbar">
        {currencies.map((c) => (
          <label key={c} className="field">
            <span>{t('treasury.spending.in', { currency: c })}</span>
            <input name={`monthly.${c}`} inputMode="decimal" dir="ltr" value={values[c]} onChange={(e) => setValues({ ...values, [c]: e.target.value })} />
          </label>
        ))}
      </div>
      <div className="actions">
        <button type="submit" className="btn" disabled={save.isPending}>
          {t('treasury.spending.save')}
        </button>
        {spending && <span className="muted">{t('treasury.spending.version', { version: spending.version, by: spending.setBy ?? '' })}</span>}
      </div>
    </Form>
  )
}

export function Differences({ rows, canResolve }: { rows: CountRow[]; canResolve: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 10 }}>
      {rows.map((c) => (
        <li key={c.id}>
          <strong>{c.location}</strong>
          {' · '}
          {t('treasury.counts.line', {
            expected: formatMoney({ amount: c.expected, currency: c.currency }, lang),
            counted: formatMoney({ amount: c.counted, currency: c.currency }, lang),
            difference: formatMoney({ amount: c.difference, currency: c.currency }, lang),
          })}
          <div>
            <small className="muted">
              {formatDate(c.countedOn, lang, { withYear: true })}
              {c.by && ` · ${c.by}`}
              {c.resolution && ` · ${c.resolution}`}
            </small>
          </div>
          {canResolve && c.status === 'Open' && <ResolveForm id={c.id} />}
        </li>
      ))}
    </ul>
  )
}

function ResolveForm({ id }: { id: string }) {
  const { t } = useTranslation()
  const resolve = useResolveCount()
  const [found, setFound] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Form
      problem={problem}
      onSubmit={() => {
        setProblem(null)
        resolve.mutate({ id, reason: found.trim() }, { onError: (e) => setProblem(treasuryRefusal(e, t)) })
      }}
    >
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.counts.found')}</span>
          <input name="reason" required value={found} maxLength={500} onChange={(e) => setFound(e.target.value)} />
        </label>
        <button type="submit" className="btn small" disabled={resolve.isPending}>
          {t('treasury.counts.resolve')}
        </button>
      </div>
    </Form>
  )
}

function CloseBooks({ closedThrough, today }: { closedThrough: string | null; today: string }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const close = useCloseBooks()
  const [through, setThrough] = useState('')
  const [note, setNote] = useState('')
  const supervise = can(state.user, 'treasury.supervise')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <section className="card" aria-labelledby="t-close">
      <h2 id="t-close">{t('treasury.close.title')}</h2>
      <p>
        {closedThrough
          ? t('treasury.close.through', { date: formatDate(closedThrough, i18n.language, { withYear: true }) })
          : t('treasury.close.open')}
      </p>
      <p className="muted">{t('treasury.close.note')}</p>
      {supervise && (
        <Form
          problem={problem}
          onSubmit={() => {
            setProblem(null)
            close.mutate(
              { through, note: note.trim() || null },
              {
                onSuccess: () => setNote(''),
                onError: (e) => {
                  const code = e instanceof ApiError ? (e.code ?? '') : ''
                  const aboutDay = ['reopen_ceo_only', 'pending_inside', 'unchanged'].includes(code)
                  setProblem(aboutDay ? { fields: { through: t(`treasury.close.errors.${code}`) } } : treasuryRefusal(e, t))
                },
              },
            )
          }}
        >
          <div className="toolbar">
            <label className="field">
              <span>{t('treasury.close.day')}</span>
              <input name="through" type="date" required value={through} max={today} onChange={(e) => setThrough(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('treasury.close.why')}</span>
              <input name="note" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
            </label>
            <button type="submit" className="btn" disabled={close.isPending}>
              {t('treasury.close.save')}
            </button>
          </div>
        </Form>
      )}
    </section>
  )
}
