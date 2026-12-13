import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import ContactButtons from '../../components/ContactButtons'
import { useAgents, useAgentsSummary } from '../../agents/api'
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
  const mayAdd = can(useAuth().state.user, 'agents.create')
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
        {mayAdd && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setAdding(true)}>
              + {t('agents.add')}
            </button>
          </div>
        )}
      </div>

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
  const { i18n } = useTranslation()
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
            <small>{agent.city}</small>
          </div>
          <ContactButtons phone={agent.phone} name={agent.fullName} />
        </div>
      </td>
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
