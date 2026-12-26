import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import ContactButtons from '../../components/ContactButtons'
import ExportButton from '../../components/ExportButton'
import { useAgents, useAgentsSummary, usePendingTransfers } from '../../agents/api'
import { marketName, useMarkets } from '../../agents/markets'
import type { AgentListFilter, AgentListItem } from '../../agents/types'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatMoneyList } from '../../lib/format'
import AgentFormDialog from './AgentFormDialog'

const filters: AgentListFilter[] = ['All', 'MissingReceipts', 'Active', 'Suspended']

export default function AgentsPage() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  // R03-01: management, the market managers and the admissions manager add agents.
  const user = useAuth().state.user
  // Into their own markets: whoever has none has nowhere to add one.
  const mayCreate = can(user, 'agents.create')
  const markets = useMarkets({ enabled: mayCreate })
  const mayAdd = mayCreate && (markets.data ?? []).some((m) => m.canAddAgents)
  const reviewer = can(user, 'agents.approve_transfer')
  const transfers = usePendingTransfers(reviewer)
  const [filter, setFilter] = useState<AgentListFilter>('All')
  const [search, setSearch] = useState('')
  const [adding, setAdding] = useState(false)
  const summary = useAgentsSummary()
  const agents = useAgents(filter, search)
  const lang = i18n.language

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('agents.title')}</h1>
          <p>{t('agents.subtitle')}</p>
        </div>
        <div className="actions">
          <ExportButton table="agents" params={{ filter, search }} />
          {mayAdd && (
            <button type="button" className="btn primary" onClick={() => setAdding(true)}>
              + {t('agents.add')}
            </button>
          )}
        </div>
      </div>

      {/* R03-04: account transfers waiting for the deputy. */}
      {(transfers.data?.length ?? 0) > 0 && (
        <section className="card" aria-labelledby="pending-transfers">
          <h2 id="pending-transfers">{t('agents.owner.pendingTitle', { count: transfers.data!.length })}</h2>
          <ul className="file-list">
            {transfers.data!.map((tr) => (
              <li key={tr.id}>
                <Link to={`/agents/${tr.agentId}`}>
                  <b>{tr.agentName}</b>
                </Link>{' '}
                <small className="muted">
                  {t('agents.owner.fromTo', { from: tr.from?.name ?? t('agents.owner.nobody'), to: tr.to.name })} ·{' '}
                  {t('agents.owner.askedBy', { name: tr.requestedBy })}
                </small>
              </li>
            ))}
          </ul>
        </section>
      )}

      {summary.data && (
        <div className="boxes">
          <StatBox
            label={t('agents.stats.active')}
            value={summary.data.activeAgents}
            note={<span className="pill muted">{t('agents.stats.suspended', { count: summary.data.suspendedAgents })}</span>}
          />
          <StatBox
            label={t('agents.stats.pendingReview')}
            value={summary.data.pendingReview}
            alert={summary.data.pendingReview > 0}
            note={<span className="pill warn">{t('agents.stats.receiptsUploaded')}</span>}
          />
          <StatBox
            label={t('agents.stats.missing')}
            value={summary.data.missingReceipts}
            note={
              <span className="pill muted">
                {t('agents.stats.atAgents', { count: summary.data.agentsWithMissingReceipts })}
              </span>
            }
          />
          <StatBox
            label={t('agents.stats.commissions')}
            value={formatMoneyList(summary.data.commissionsDue, lang)}
            note={<span className="pill info">{t('agents.stats.readyToPay')}</span>}
          />
        </div>
      )}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('agents.search')}
            aria-label={t('agents.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="filters" role="group" aria-label={t('agents.filterLabel')}>
            {filters.map((f) => (
              <button key={f} type="button" aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t(`agents.filters.${f}`)}
              </button>
            ))}
          </div>
        </div>

        <QueryState query={agents}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('agents.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('agents.cols.agent')}</th>
                      <th className="hide-sm">{t('agents.owner.owner')}</th>
                      <th>{t('agents.cols.students')}</th>
                      <th>{t('agents.cols.receipts')}</th>
                      <th className="hide-sm">{t('agents.cols.toReview')}</th>
                      <th>{t('agents.cols.commissions')}</th>
                      <th aria-hidden="true" />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((agent) => (
                      <AgentRow key={agent.id} agent={agent} onOpen={() => void navigate(`/agents/${agent.id}`)} />
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>

      <AgentFormDialog
        open={adding}
        onClose={() => setAdding(false)}
        onSaved={(agent) => {
          setAdding(false)
          void navigate(`/agents/${agent.id}`)
        }}
      />
    </>
  )
}

function AgentRow({ agent, onOpen }: { agent: AgentListItem; onOpen: () => void }) {
  const { t, i18n } = useTranslation()
  // Another market's agent: name and owner only (R03-02).
  if (agent.limited)
    return (
      <tr className="limited">
        <td>
          <div className="who">
            <span className="avatar" aria-hidden="true">
              {agent.fullName.trim().charAt(0)}
            </span>
            <div>
              <b>{agent.fullName}</b>
              <small>{agent.market && marketName(agent.market, i18n.language)}</small>
            </div>
          </div>
        </td>
        <td className="hide-sm">{agent.owner?.name ?? '—'}</td>
        <td colSpan={5} className="muted">
          {t('agents.owner.otherMarket')}
        </td>
      </tr>
    )
  return (
    <tr className="clickable" onClick={onOpen}>
      <td>
        <div className="who">
          <span className="avatar" aria-hidden="true">
            {agent.fullName.trim().charAt(0)}
          </span>
          <div>
            {/* A real link keeps the row reachable by keyboard and screen readers. */}
            <a href={`/agents/${agent.id}`} onClick={(e) => e.preventDefault()}>
              <b>{agent.fullName}</b>
            </a>
            <small>
              {agent.city} · {agent.market ? marketName(agent.market, i18n.language) : t('markets.none')}
              {agent.parent && ` · ${t('agents.sub.under')} ${agent.parent.name}`}
            </small>
          </div>
          <ContactButtons phone={agent.phone} name={agent.fullName} />
        </div>
      </td>
      <td className="hide-sm">{agent.owner?.name ?? <span className="muted">—</span>}</td>
      <td>{agent.studentCount}</td>
      <td>
        <ReceiptsPill agent={agent} />
      </td>
      <td className="hide-sm">{agent.pendingReview}</td>
      <td>{formatMoneyList(agent.commissionsDue, i18n.language)}</td>
      <td className="chev" aria-hidden="true">
        ›
      </td>
    </tr>
  )
}

function ReceiptsPill({ agent }: { agent: AgentListItem }) {
  const { t } = useTranslation()
  if (agent.status === 'Suspended') return <span className="pill muted">{t('agents.status.Suspended')}</span>
  if (agent.missingReceipts > 0)
    return <span className="pill warn">{t('agents.missingCount', { count: agent.missingReceipts })}</span>
  return <span className="pill info">{t('agents.complete')}</span>
}
