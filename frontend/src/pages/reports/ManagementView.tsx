import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, type Permission } from '../../auth/types'
import StatBox from '../../components/StatBox'
import { formatDate, formatMoney, formatMoneyList, type Money } from '../../lib/format'
import { agingColumns, filterQuery, type Comparison, type ManagementSummary, type Metric, type Pace, type PeriodFilter } from '../../reports/types'

/** A figure as a link to its rows, under the dashboard's filters or others in their place. */
type Open = (metric: Metric, children: ReactNode, over?: PeriodFilter) => ReactNode

/**
 * The management figures (R12-01, R12-02), in the spec's order: liquidity, commitments and approvals first, then
 * collections, profit, registrations and the target. With `filter`, every figure opens the rows behind it; a saved
 * daily report shows the figures as they were, without links.
 */
/** What opens the page behind each waiting item; without it the item is a number, not a link. */
const opens: Partial<Record<string, Permission>> = {
  CommissionsToReview: 'commissions.manage',
  ClaimsOpen: 'commissions.manage',
  OffersPending: 'leads.manage',
  PersonalFunding: 'treasury.view',
  CashDifferences: 'treasury.view',
  PayrollApprovals: 'payroll.approve',
}

export default function ManagementView({ summary, filter }: { summary: ManagementSummary; filter: PeriodFilter | null }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const money = (list: Money[]) => formatMoneyList(list, lang)
  const open: Open = (metric, children, over) =>
    filter === null ? children : <Link to={`/management/${metric}?${filterQuery({ ...filter, ...over })}`}>{children}</Link>

  const due = summary.commitments.filter((c) => c.status === 'Due').map((c) => c.amount)
  const requested = summary.commitments.filter((c) => c.status === 'PayoutRequested').map((c) => c.amount)
  const collected = summary.collections.map((c) => ({ amount: c.total, currency: c.currency }))
  const cash = summary.collections.map((c) => ({ amount: c.cash, currency: c.currency }))
  const profit = summary.profit.map((p) => ({ amount: p.profit, currency: p.currency }))
  const waiting = summary.approvals.filter((a) => a.count > 0)
  const user = useAuth().state.user
  const mayOpen = (kind: string) => !opens[kind] || can(user, opens[kind])
  const liquidity = summary.liquidity.lines ?? []
  const available = liquidity.map((l) => ({ amount: l.available, currency: l.currency }))

  return (
    <>
      <section className="card" aria-labelledby="mgmt-now">
        <h2 id="mgmt-now">{t('reports.sections.now')}</h2>
        <div className="boxes">
          <StatBox
            label={t('reports.cards.liquidity')}
            alert={liquidity.some((l) => l.warning)}
            value={
              summary.liquidity.available
                ? open('liquidity', money(available))
                : t('reports.unavailable')
            }
            note={
              <small className="muted">
                {summary.liquidity.available
                  ? liquidity
                      .map((l) =>
                        l.months === null
                          ? t('reports.liquidity.noSpending', { currency: l.currency })
                          : t(l.warning ? 'reports.liquidity.short' : 'reports.liquidity.months', { currency: l.currency, months: l.months }),
                      )
                      .join(' · ')
                  : summary.liquidity.unavailable === 'noLocations'
                    ? t('reports.liquidity.noLocations')
                    : t('reports.liquidityWhy')}
              </small>
            }
          />
          <StatBox
            label={t('reports.cards.commitments')}
            value={open('commitments', money([...due, ...requested]))}
            note={
              <small className="muted">
                {t('reports.commitmentsNote', { due: money(due), requested: money(requested) })}
              </small>
            }
          />
          <StatBox
            label={t('reports.cards.receivables')}
            value={open('receivables', money(summary.receivables.confirmed))}
            note={<small className="muted">{t('reports.receivablesNote', { expected: money(summary.receivables.expected) })}</small>}
          />
          {(summary.netAssets ?? []).map((n) => {
            const part = (amount: number) => money([{ amount, currency: n.currency }])
            return (
              <StatBox
                key={n.currency}
                label={t('reports.cards.netAssets', { currency: n.currency })}
                alert={n.total < 0}
                value={open('netAssets', part(n.total))}
                note={
                  <small className="muted">
                    {(
                      [
                        ['Cash', n.cash],
                        ['OwedToUs', n.owedToUs],
                        ['Commissions', n.commissions],
                        ['Grants', n.grants],
                        ['Assets', n.assets],
                        ['OwedByUs', n.owedByUs],
                      ] as const
                    )
                      .filter(([, amount]) => amount !== 0)
                      .map(([k, amount]) => `${t(`reports.netParts.${k}`)} ${part(amount)}`)
                      .join(' · ')}
                  </small>
                }
              />
            )
          })}
        </div>
        <h3>{t('reports.cards.approvals')}</h3>
        {waiting.length === 0 ? (
          <p className="muted">{t('reports.noApprovals')}</p>
        ) : (
          <ul className="approvals" style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 6 }}>
            {waiting.map((a) => (
              <li key={a.kind}>
                {filter === null || !mayOpen(a.kind) ? (
                  t(`reports.approvals.${a.kind}`, { count: a.count })
                ) : (
                  <Link to={a.link}>{t(`reports.approvals.${a.kind}`, { count: a.count })}</Link>
                )}
              </li>
            ))}
          </ul>
        )}
      </section>

      {summary.aging && (
        <section className="card" aria-labelledby="mgmt-aging">
          <h2 id="mgmt-aging">{t('reports.aging.title')}</h2>
          <p className="muted">{t('reports.aging.hint')}</p>
          {summary.aging.length === 0 ? (
            <p className="empty">{t('reports.aging.none')}</p>
          ) : (
            <>
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('reports.aging.group')}</th>
                      {agingColumns.map((c) => (
                        <th key={c}>{t(`reports.aging.columns.${c}`)}</th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {summary.aging.map((a) => (
                      <tr key={`${a.group}-${a.currency}`}>
                        <th scope="row">
                          {t(`reports.aging.groups.${a.group}`)} <small className="muted">{a.currency}</small>
                        </th>
                        {agingColumns.map((c) => (
                          <td key={c}>{a[c] === 0 ? '—' : formatMoney({ amount: a[c], currency: a.currency }, lang)}</td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {filter !== null && <p>{open('aging', t('reports.aging.details'))}</p>}
            </>
          )}
        </section>
      )}

      <section className="card" aria-labelledby="mgmt-period">
        <h2 id="mgmt-period">
          {t('reports.sections.period', { from: formatDate(summary.from, lang, { withYear: true }), to: formatDate(summary.to, lang, { withYear: true }) })}
        </h2>
        <div className="boxes">
          <StatBox
            label={t('reports.cards.collections')}
            value={open('collections', money(collected))}
            note={<small className="muted">{t('reports.cashNote', { cash: money(cash) })}</small>}
          />
          <StatBox
            label={t('reports.cards.profit')}
            value={open('profit', money(profit))}
            note={<small className="muted">{t('reports.profitNote')}</small>}
          />
          <StatBox label={t('reports.metrics.applications')} value={open('applications', summary.counts.applications)} />
          <StatBox label={t('reports.metrics.applicants')} value={open('applicants', summary.counts.applicants)} />
          <StatBox label={t('reports.metrics.registrations')} value={open('registrations', summary.counts.registrations)} />
          <StatBox label={t('reports.metrics.people')} value={open('people', summary.counts.registeredPeople)} />
        </div>
      </section>

      {summary.target && summary.season && (
        <section className="card" aria-labelledby="mgmt-target">
          <h2 id="mgmt-target">{t('reports.target.title', { target: summary.target.target, season: summary.season.name })}</h2>
          <p className="muted">
            {summary.target.ended
              ? t('reports.target.ended')
              : t('reports.target.daysLeft', { count: summary.target.daysLeft, day: summary.season.day, length: summary.season.length })}
          </p>
          <div className="boxes">
            {/* Everyone since the season's first day, whatever the period above. */}
            {(['people', 'registrations'] as const).map((m) => {
              const pace = summary.target![m]
              return (
                <PaceBox
                  key={m}
                  label={t(`reports.metrics.${m}`)}
                  pace={pace}
                  value={summary.season!.day > 0 ? open(m, pace.achieved, { period: 'season', season: summary.season!.id }) : pace.achieved}
                />
              )
            })}
          </div>
          <p className="muted">{t('reports.target.undecided')}</p>
        </section>
      )}

      <section className="card" aria-labelledby="mgmt-compare">
        <h2 id="mgmt-compare">{t('reports.compare.title')}</h2>
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th>{t('reports.compare.span')}</th>
                {(['applications', 'applicants', 'registrations', 'people'] as const).map((m) => (
                  <th key={m}>{t(`reports.metrics.${m}`)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {summary.comparisons.map((c) => (
                <ComparisonRow key={c.span} comparison={c} open={open} />
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </>
  )
}

function PaceBox({ label, pace, value }: { label: string; pace: Pace; value: ReactNode }) {
  const { t } = useTranslation()
  const note = pace.reached
    ? t('reports.target.reached')
    : pace.requiredDaily === null
      ? t('reports.target.shortfall', { count: pace.shortfall })
      : t('reports.target.perDay', { count: pace.requiredDaily, remaining: pace.remaining })
  return <StatBox label={label} value={value} note={<small className="muted">{note}</small>} alert={!pace.reached && pace.requiredDaily === null} />
}

const signed = (n: number) => (n > 0 ? `+${n}` : String(n))

function ComparisonRow({ comparison: c, open }: { comparison: Comparison; open: Open }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const range = (from: string, to: string) =>
    from === to ? formatDate(from, lang, { withYear: true }) : `${formatDate(from, lang)} – ${formatDate(to, lang, { withYear: true })}`
  return (
    <tr>
      <td>
        {t(`reports.compare.spans.${c.span}`)}
        <div>
          <small className="muted">
            {range(c.from, c.to)}
            {c.previousFrom && c.previousTo && ` · ${t('reports.compare.against', { range: range(c.previousFrom, c.previousTo) })}`}
          </small>
        </div>
      </td>
      {c.metrics.map((m) => (
        <td key={m.metric}>
          <strong>{c.unavailable === 'notStarted' ? m.current : open(m.metric, m.current, { period: 'custom', from: c.from, to: c.to })}</strong>
          <div>
            <small className="muted">
              {c.unavailable || !c.previousFrom || !c.previousTo ? (
                t(`reports.compare.unavailable.${c.unavailable}`)
              ) : (
                <>
                  {t('reports.compare.was')} {open(m.metric, m.previous, { period: 'custom', from: c.previousFrom, to: c.previousTo })}
                  {' · '}
                  {m.percent === null && `${t('reports.compare.difference')} `}
                  {/* Left to right, so the sign stays before the number in Arabic. */}
                  <bdi dir="ltr">{m.percent !== null ? `${signed(m.percent)}%` : signed(m.difference ?? 0)}</bdi>
                </>
              )}
            </small>
          </div>
        </td>
      ))}
    </tr>
  )
}
