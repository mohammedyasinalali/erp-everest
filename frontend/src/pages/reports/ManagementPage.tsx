import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { marketName, useMarkets } from '../../agents/markets'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, type Currency } from '../../lib/format'
import { useManagement } from '../../reports/api'
import { filterQuery, noMarket, periods, readFilter, type Period, type PeriodFilter } from '../../reports/types'
import ManagementView from './ManagementView'
import { useFounder } from '../../treasury/api'
import { founderHas } from '../../treasury/types'
import { FounderBoxes } from '../treasury/FounderPage'
import SeasonsDialog from './SeasonsDialog'

function formatDateTime(iso: string, lang: string): string {
  return new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))
}

/** Ali's dashboard (R12-01, R12-02): the season, the period and its filters, then the figures. */
export default function ManagementPage() {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const manages = can(state.user, 'reports.manage')
  const [params, setParams] = useSearchParams()
  const [seasons, setSeasons] = useState(false)
  const filter = readFilter(params)
  const markets = useMarkets()
  const query = useManagement(filter)
  const set = (change: Partial<PeriodFilter>) => {
    const next = { ...filter, ...change }
    setParams(new URLSearchParams(filterQuery(next)), { replace: true })
  }
  const data = query.data
  const period = data?.period ?? filter.period ?? 'month'
  const noSeason = query.error instanceof ApiError && query.error.errors.season
  // A season that hasn't started has no "season to date": with no period chosen the figures are this month's.
  const ahead = data?.season && data.season.startsOn > data.today ? data.season : null

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('reports.title')}</h1>
          {data && (
            <p>
              {t('reports.updated', { at: formatDateTime(data.generatedAt, i18n.language) })}
              {data.season && ` · ${t('reports.seasonLabel', { name: data.season.name })}`}
            </p>
          )}
        </div>
        <div className="actions">
          <Link className="btn" to="/reports">
            {t('reports.daily.title')}
          </Link>
          <Link className="btn" to="/reports/alerts">
            {t('reports.alerts.title')}
          </Link>
          {manages && (
            <button type="button" className="btn" onClick={() => setSeasons(true)}>
              {t('reports.seasons.title')}
            </button>
          )}
        </div>
      </div>

      <section className="card">
        <div className="toolbar">
          <label className="field">
            <span>{t('reports.filters.season')}</span>
            <select value={data?.season?.id ?? filter.season ?? ''} onChange={(e) => set({ season: e.target.value || undefined })}>
              {!data?.season && <option value="">—</option>}
              {(data?.seasons ?? []).map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('reports.filters.period')}</span>
            <select value={period} onChange={(e) => set({ period: e.target.value as Period })}>
              {periods.map((p) => (
                <option key={p} value={p}>
                  {t(`reports.periods.${p}`)}
                </option>
              ))}
            </select>
          </label>
          {period === 'custom' && (
            <>
              <label className="field">
                <span>{t('reports.filters.from')}</span>
                <input type="date" value={filter.from ?? ''} onChange={(e) => set({ from: e.target.value || undefined })} />
              </label>
              <label className="field">
                <span>{t('reports.filters.to')}</span>
                <input type="date" value={filter.to ?? ''} onChange={(e) => set({ to: e.target.value || undefined })} />
              </label>
            </>
          )}
          <label className="field">
            <span>{t('reports.filters.market')}</span>
            <select value={filter.market ?? ''} onChange={(e) => set({ market: e.target.value || undefined })}>
              <option value="">{t('reports.filters.allMarkets')}</option>
              {(markets.data ?? []).map((m) => (
                <option key={m.id} value={m.id}>
                  {marketName(m, i18n.language)}
                </option>
              ))}
              <option value={noMarket}>{t('reports.filters.noMarket')}</option>
            </select>
          </label>
          <label className="field">
            <span>{t('reports.filters.currency')}</span>
            <select value={filter.currency ?? ''} onChange={(e) => set({ currency: (e.target.value || undefined) as Currency | undefined })}>
              <option value="">{t('reports.filters.allCurrencies')}</option>
              {currencies.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </label>
        </div>
        {ahead && (
          <p className="notice" role="status">
            {t('reports.seasonAhead', { name: ahead.name, date: formatDate(ahead.startsOn, i18n.language, { withYear: true }) })}
            {!filter.period && ` ${t('reports.seasonAheadMonth')}`}
          </p>
        )}
        {filter.market && <p className="muted">{t('reports.filters.companyWide')}</p>}
        {noSeason && (
          <p className="notice" role="alert">
            {t('reports.needSeason')}
          </p>
        )}
        {query.error instanceof ApiError && !noSeason && query.error.status === 400 && (
          <p className="notice" role="alert">
            {t('reports.badPeriod')}
          </p>
        )}
      </section>

      {!(query.error instanceof ApiError && query.error.status === 400) && (
        <QueryState query={query}>{(summary) => <ManagementView summary={summary} filter={{ ...filter, period: summary.period, season: summary.season?.id }} />}</QueryState>
      )}

      {can(state.user, 'founder.account') && <FounderCard />}

      <SeasonsDialog open={seasons} seasons={data?.seasons ?? []} onClose={() => setSeasons(false)} />
    </>
  )
}

/** The founder's own account, apart from the company's figures and shown to the CEO alone (R08-03). */
function FounderCard() {
  const { t } = useTranslation()
  const founder = useFounder()
  const lines = (founder.data?.lines ?? []).filter(founderHas)
  return (
    <section className="card" aria-labelledby="mgmt-founder">
      <h2 id="mgmt-founder">
        <Link to="/treasury/founder">{t('founder.title')}</Link>
      </h2>
      <p className="muted">{t('founder.onlyYou')}</p>
      {founder.isSuccess && lines.length === 0 && <p className="empty">{t('founder.none')}</p>}
      {lines.map((l) => (
        <FounderBoxes key={l.currency} line={l} />
      ))}
    </section>
  )
}
