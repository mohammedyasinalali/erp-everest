import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import ContactButtons from '../../components/ContactButtons'
import { useAgent, useSetAgentStatus } from '../../agents/api'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import type { AgentProfile } from '../../agents/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoneyList } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'
import AgentFormDialog from './AgentFormDialog'
import AgentOwnerCard from './AgentOwnerCard'
import AgentPeopleCard from './AgentPeopleCard'
import AgentRatesCard from './AgentRatesCard'
import { mayGiveTasks } from '../../tasks/types'
import TaskFormDialog from '../tasks/TaskFormDialog'
import CommissionsTab from './tabs/CommissionsTab'
import DocumentsTab from './tabs/DocumentsTab'
import InstallmentsTab from './tabs/InstallmentsTab'
import ReportTab from './tabs/ReportTab'

type Tab = 'installments' | 'documents' | 'commissions' | 'report'
const tabKeys: Tab[] = ['installments', 'documents', 'commissions', 'report']

/** A link can name the tab it is about: "/agents/{id}#commissions" (a notification about a share). */
const tabOf = (hash: string) => tabKeys.find((key) => hash === `#${key}`)

export default function AgentProfilePage() {
  const { id = '' } = useParams()
  const agent = useAgent(id)

  if (agent.error instanceof ApiError && agent.error.status === 404) return <NotFoundPage />
  return <QueryState query={agent}>{(data) => <Profile agent={data} />}</QueryState>
}

function Profile({ agent }: { agent: AgentProfile }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { hash } = useLocation()
  const [tab, setTab] = useState<Tab>(tabOf(hash) ?? 'installments')
  // Followed when the page is already open too: the link changes the hash, not the page.
  const [linked, setLinked] = useState(hash)
  if (hash !== linked) {
    setLinked(hash)
    setTab(tabOf(hash) ?? tab)
  }

  const [editing, setEditing] = useState(false)
  const [addingTask, setAddingTask] = useState(false)
  const [confirmSuspend, setConfirmSuspend] = useState(false)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const setStatus = useSetAgentStatus(agent.id)
  const tabIds = useId()
  const tabRefs = useRef<Partial<Record<Tab, HTMLButtonElement | null>>>({})
  // The tabs are at the end of a long page: a link that names one brings it into view. jsdom has no scrolling.
  const tabsCard = useRef<HTMLElement>(null)
  useEffect(() => {
    if (tabOf(hash)) tabsCard.current?.scrollIntoView?.({ block: 'start' })
  }, [hash])
  const suspended = agent.status === 'Suspended'
  const { state } = useAuth()
  const navigate = useNavigate()
  const isAdmin = state.user?.role === 'Admin'
  const mayManage = can(state.user, 'agents.manage')

  const tabs: { key: Tab; count?: number }[] = [
    { key: 'installments', count: agent.installmentCount },
    { key: 'documents', count: agent.documentCount },
    { key: 'commissions', count: agent.commissionCount },
    { key: 'report' },
  ]

  function changeStatus(action: 'suspend' | 'activate') {
    setProblem(null)
    setStatus.mutate(action, {
      onSuccess: () => setConfirmSuspend(false),
      onError: () => setProblem({ text: t('common.saveError') }),
    })
  }

  /** WAI-ARIA tabs: arrows move between tabs (mirrored in RTL), Home/End jump to the ends. */
  function onTabKey(e: KeyboardEvent<HTMLButtonElement>) {
    const index = tabs.findIndex((x) => x.key === tab)
    const step = i18n.dir(lang) === 'rtl' ? -1 : 1
    let next: number
    if (e.key === 'ArrowRight') next = index + step
    else if (e.key === 'ArrowLeft') next = index - step
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = tabs.length - 1
    else return
    e.preventDefault()
    const key = tabs[(next + tabs.length) % tabs.length].key
    setTab(key)
    tabRefs.current[key]?.focus()
  }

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
              {agent.parent && (
                <span>
                  {t('agents.sub.under')} <Link to={`/agents/${agent.parent.id}`}>{agent.parent.name}</Link>
                </span>
              )}
              {agent.logins.length === 0 && <span>{t('agents.noLogin')}</span>}
            </p>
          </div>
        </div>
        <div className="actions">
          {isAdmin && (
            <button type="button" className="btn" onClick={() => void navigate(`/users?newAgent=${agent.id}`)}>
              {agent.logins.length === 0 ? t('agents.createLogin') : t('agents.addLogin')}
            </button>
          )}
          {mayGiveTasks(state.user) && (
            <button type="button" className="btn" onClick={() => setAddingTask(true)}>
              + {t('tasks.short')}
            </button>
          )}
          {mayManage && (
            <button type="button" className="btn" onClick={() => setEditing(true)}>
              {t('common.edit')}
            </button>
          )}
          {!mayManage ? null : suspended ? (
            <button
              type="button"
              className="btn primary"
              disabled={setStatus.isPending}
              onClick={() => changeStatus('activate')}
            >
              {t('agents.activate')}
            </button>
          ) : (
            <button
              type="button"
              className="btn danger"
              onClick={() => {
                setProblem(null)
                setConfirmSuspend(true)
              }}
            >
              {t('agents.suspend')}
            </button>
          )}
        </div>
      </div>

      {problem && !confirmSuspend && (
        <p className="notice" role="alert">
          {problem.text}
        </p>
      )}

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

      <AgentOwnerCard agent={agent} />
      <AgentPeopleCard agent={agent} mayManage={mayManage} />
      {agent.canSeeRates && <AgentRatesCard agent={agent} mayManage={mayManage} />}

      <section className="card" ref={tabsCard}>
        <div className="tabs" role="tablist">
          {tabs.map(({ key, count }) => (
            <button
              key={key}
              type="button"
              role="tab"
              ref={(el) => {
                tabRefs.current[key] = el
              }}
              id={`${tabIds}-tab-${key}`}
              aria-selected={tab === key}
              aria-controls={`${tabIds}-pane-${key}`}
              tabIndex={tab === key ? 0 : -1}
              onClick={() => setTab(key)}
              onKeyDown={onTabKey}
            >
              {t(`agents.tabs.${key}`)}
              {count !== undefined && <span className="n">{count}</span>}
            </button>
          ))}
        </div>
        {/* One panel per tab so every tab's aria-controls names a real element; only the open one has content. */}
        {tabs.map(({ key }) => (
          <div
            key={key}
            role="tabpanel"
            id={`${tabIds}-pane-${key}`}
            aria-labelledby={`${tabIds}-tab-${key}`}
            hidden={tab !== key}
          >
            {tab === key && key === 'installments' && <InstallmentsTab agentId={agent.id} mayReview={can(state.user, 'enrollments.manage')} />}
            {tab === key && key === 'documents' && <DocumentsTab agentId={agent.id} mayAdd={mayManage} />}
            {tab === key && key === 'commissions' && <CommissionsTab agentId={agent.id} />}
            {tab === key && key === 'report' && <ReportTab agentId={agent.id} />}
          </div>
        ))}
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
        problem={problem}
        danger
        onClose={() => {
          setProblem(null)
          setConfirmSuspend(false)
        }}
        onSubmit={() => changeStatus('suspend')}
      />
    </>
  )
}
