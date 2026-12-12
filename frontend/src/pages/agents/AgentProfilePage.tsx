import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import ContactButtons from '../../components/ContactButtons'
import { useAgent, useSetAgentStatus } from '../../agents/api'
import { useAuth } from '../../auth/context'
import type { AgentProfile } from '../../agents/types'
import Dialog from '../../components/Dialog'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoneyList } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'
import AgentFormDialog from './AgentFormDialog'
import TaskFormDialog from '../tasks/TaskFormDialog'
import CommissionsTab from './tabs/CommissionsTab'
import DocumentsTab from './tabs/DocumentsTab'
import InstallmentsTab from './tabs/InstallmentsTab'
import ReportTab from './tabs/ReportTab'

type Tab = 'installments' | 'documents' | 'commissions' | 'report'

export default function AgentProfilePage() {
  const { id = '' } = useParams()
  const agent = useAgent(id)

  if (agent.error instanceof ApiError && agent.error.status === 404) return <NotFoundPage />
  return <QueryState query={agent}>{(data) => <Profile agent={data} />}</QueryState>
}

function Profile({ agent }: { agent: AgentProfile }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [tab, setTab] = useState<Tab>('installments')
  const [editing, setEditing] = useState(false)
  const [addingTask, setAddingTask] = useState(false)
  const [confirmSuspend, setConfirmSuspend] = useState(false)
  const setStatus = useSetAgentStatus(agent.id)
  const suspended = agent.status === 'Suspended'
  const { state } = useAuth()
  const navigate = useNavigate()
  const isAdmin = state.user?.role === 'Admin'

  const tabs: { key: Tab; count?: number }[] = [
    { key: 'installments', count: agent.installmentCount },
    { key: 'documents', count: agent.documentCount },
    { key: 'commissions', count: agent.commissionCount },
    { key: 'report' },
  ]

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/agents">{t('agents.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{agent.fullName}</span>
      </nav>

      <div className="page-head">
        <div className="who">
          <span className="avatar lg" aria-hidden="true">
            {agent.fullName.trim().charAt(0)}
          </span>
          <div>
            <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
              {agent.fullName}
              <span className={suspended ? 'pill muted' : 'pill info'} style={{ fontSize: 13 }}>
                {t(`agents.status.${agent.status}`)}
              </span>
            </h1>
            <p style={{ display: 'flex', gap: 18, flexWrap: 'wrap', fontSize: 14 }}>
              <span>{t('agents.location', { city: agent.city, country: agent.country })}</span>
              <span className="phone-line">
                <span dir="ltr">{agent.phone}</span>
                <ContactButtons phone={agent.phone} name={agent.fullName} />
              </span>
              {agent.contractEndsOn && (
                <span>{t('agents.contractUntil', { date: formatDate(agent.contractEndsOn, lang, { withYear: true }) })}</span>
              )}
              {agent.loginEmail ? (
                <span>
                  {t('agents.login')}: <span dir="ltr">{agent.loginEmail}</span>
                </span>
              ) : (
                <span>{t('agents.noLogin')}</span>
              )}
            </p>
          </div>
        </div>
        <div className="actions">
          {isAdmin && !agent.loginEmail && (
            <button type="button" className="btn" onClick={() => void navigate(`/users?newAgent=${agent.id}`)}>
              {t('agents.createLogin')}
            </button>
          )}
          <button type="button" className="btn" onClick={() => setAddingTask(true)}>
            + {t('tasks.short')}
          </button>
          <button type="button" className="btn" onClick={() => setEditing(true)}>
            {t('common.edit')}
          </button>
          {suspended ? (
            <button
              type="button"
              className="btn primary"
              disabled={setStatus.isPending}
              onClick={() => setStatus.mutate('activate')}
            >
              {t('agents.activate')}
            </button>
          ) : (
            <button type="button" className="btn danger" onClick={() => setConfirmSuspend(true)}>
              {t('agents.suspend')}
            </button>
          )}
        </div>
      </div>

      <div className="boxes three">
        <StatBox
          label={t('agents.stats.missing')}
          value={agent.missingReceipts}
          alert={agent.missingReceipts > 0}
          note={
            agent.pendingReview > 0 && (
              <span className="pill warn">{t('agents.profile.pendingNote', { count: agent.pendingReview })}</span>
            )
          }
        />
        <StatBox
          label={t('agents.profile.commissionsDue')}
          value={formatMoneyList(agent.commissionsDue, lang)}
          note={
            <span className="pill info">{t('agents.profile.dueCount', { count: agent.dueCommissionCount })}</span>
          }
        />
        <StatBox
          label={t('agents.profile.students')}
          value={agent.studentCount}
          note={
            <span className="pill muted">{t('agents.profile.newThisMonth', { count: agent.newStudentsThisMonth })}</span>
          }
        />
      </div>

      <section className="card">
        <div className="tabs" role="tablist">
          {tabs.map(({ key, count }) => (
            <button
              key={key}
              type="button"
              role="tab"
              id={`tab-${key}`}
              aria-selected={tab === key}
              aria-controls={`pane-${key}`}
              onClick={() => setTab(key)}
            >
              {t(`agents.tabs.${key}`)}
              {count !== undefined && <span className="n">{count}</span>}
            </button>
          ))}
        </div>
        <div role="tabpanel" id={`pane-${tab}`} aria-labelledby={`tab-${tab}`}>
          {tab === 'installments' && <InstallmentsTab agentId={agent.id} />}
          {tab === 'documents' && <DocumentsTab agentId={agent.id} />}
          {tab === 'commissions' && <CommissionsTab agentId={agent.id} />}
          {tab === 'report' && <ReportTab agentId={agent.id} />}
        </div>
      </section>

      <TaskFormDialog
        open={addingTask}
        about={{ kind: 'agent', id: agent.id, name: agent.fullName }}
        onClose={() => setAddingTask(false)}
      />
      <AgentFormDialog open={editing} agent={agent} onClose={() => setEditing(false)} onSaved={() => setEditing(false)} />

      <Dialog
        open={confirmSuspend}
        title={t('agents.suspendTitle', { name: agent.fullName })}
        subtitle={t('agents.suspendBody')}
        submitLabel={t('agents.suspend')}
        submitting={setStatus.isPending}
        danger
        onClose={() => setConfirmSuspend(false)}
        onSubmit={() => setStatus.mutate('suspend', { onSuccess: () => setConfirmSuspend(false) })}
      />
    </>
  )
}
