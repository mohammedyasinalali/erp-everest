import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, todayIso } from '../../lib/format'
import { useDeleteTask, useTasks, useTaskStep } from '../../tasks/api'
import { mayGiveTasks } from '../../tasks/types'
import type { TaskFilter, TaskRow, TaskView } from '../../tasks/types'
import TaskFormDialog from './TaskFormDialog'

const allViews: TaskView[] = ['Mine', 'Created', 'All']
const filters: TaskFilter[] = ['Open', 'Overdue', 'Awaiting', 'Done', 'All']

function pick<T extends string>(value: string | null, allowed: T[], fallback: T): T {
  return allowed.includes(value as T) ? (value as T) : fallback
}

/** Company tasks: mine, the ones I gave, everyone's; finish, approve or send back. */
export default function TasksPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const mayGive = mayGiveTasks(useAuth().state.user)
  // "The ones I gave" is only for those who give tasks.
  const views = mayGive ? allViews : allViews.filter((v) => v !== 'Created')
  const view = pick(params.get('view'), views, 'Mine')
  const filter = pick(params.get('filter'), filters, 'Open')
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const [editing, setEditing] = useState<TaskRow | 'new' | null>(params.get('new') && mayGive ? 'new' : null)
  const [returning, setReturning] = useState<TaskRow | null>(null)
  const [deleting, setDeleting] = useState<TaskRow | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [deleteProblem, setDeleteProblem] = useState<FormProblem | null>(null)
  const tasks = useTasks(view, filter, query)
  const step = useTaskStep()
  const remove = useDeleteTask()

  useEffect(() => {
    const timer = setTimeout(() => setQuery(search), 300)
    return () => clearTimeout(timer)
  }, [search])

  function set(next: { view?: TaskView; filter?: TaskFilter }) {
    setParams({ view: next.view ?? view, filter: next.filter ?? filter }, { replace: true })
  }

  function run(input: Parameters<typeof step.mutate>[0], after?: () => void) {
    setError(null)
    step.mutate(input, {
      onSuccess: after,
      onError: (err) => {
        after?.()
        setError(err instanceof ApiError && err.code === 'task_changed' ? t('tasks.changed') : t('common.saveError'))
      },
    })
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('nav.tasks')}</h1>
          <p>{t('tasks.subtitle')}</p>
        </div>
        {mayGive && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setEditing('new')}>
              + {t('tasks.add')}
            </button>
          </div>
        )}
      </div>

      <section className="card">
        <div className="tabs" role="tablist">
          {views.map((v) => (
            <button key={v} type="button" role="tab" aria-selected={view === v} onClick={() => set({ view: v })}>
              {t(`tasks.views.${v}`)}
            </button>
          ))}
        </div>
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('tasks.search')}
            aria-label={t('tasks.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="filters" role="group" aria-label={t('tasks.filterLabel')}>
            {filters.map((f) => (
              <button key={f} type="button" aria-pressed={filter === f} onClick={() => set({ filter: f })}>
                {t(`tasks.filters.${f}`)}
              </button>
            ))}
          </div>
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <QueryState query={tasks}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('tasks.none')}</p>
            ) : (
              <ul className="task-list">
                {rows.map((task) => (
                  <TaskItem
                    key={task.id}
                    task={task}
                    busy={step.isPending}
                    onStep={(s) => run({ id: task.id, step: s })}
                    onReturn={() => {
                      setNote('')
                      setReturning(task)
                    }}
                    onEdit={() => setEditing(task)}
                    onDelete={() => setDeleting(task)}
                  />
                ))}
              </ul>
            )
          }
        </QueryState>
      </section>

      <TaskFormDialog
        open={editing !== null}
        task={editing === 'new' || editing === null ? undefined : editing}
        onClose={() => {
          setEditing(null)
          if (params.get('new')) set({})
        }}
      />
      <Dialog
        open={returning !== null}
        title={t('tasks.returnTitle')}
        subtitle={returning?.title}
        submitLabel={t('tasks.return')}
        submitting={step.isPending}
        onClose={() => setReturning(null)}
        onSubmit={() => {
          if (!returning) return
          run({ id: returning.id, step: 'return', note: note.trim() }, () => setReturning(null))
        }}
      >
        <label className="field">
          <span>{t('tasks.returnNote')}</span>
          <textarea name="note" required maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      </Dialog>
      <Dialog
        open={deleting !== null}
        title={t('tasks.deleteTitle', { title: deleting?.title ?? '' })}
        subtitle={t('students.confirm.cannotUndo')}
        submitLabel={t('common.delete')}
        submitting={remove.isPending}
        danger
        problem={deleteProblem}
        onClose={() => {
          setDeleteProblem(null)
          setDeleting(null)
        }}
        onSubmit={() => {
          if (!deleting) return
          setDeleteProblem(null)
          // Keep the dialog open on failure so the error is seen and the delete can be retried.
          remove.mutate(deleting.id, { onSuccess: () => setDeleting(null), onError: () => setDeleteProblem({ text: t('common.saveError') }) })
        }}
      />
    </>
  )
}

function TaskItem({
  task,
  busy,
  onStep,
  onReturn,
  onEdit,
  onDelete,
}: {
  task: TaskRow
  busy: boolean
  onStep: (step: 'complete' | 'approve' | 'reopen') => void
  onReturn: () => void
  onEdit: () => void
  onDelete: () => void
}) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const lang = i18n.language
  const me = state.user?.id
  const done = task.status === 'Done'
  const canReopen = done && (task.createdBy.id === me || task.assignee?.id === me || state.user?.role === 'Admin')

  return (
    <li className={`task ${done ? 'task-done' : ''}`}>
      {task.canComplete ? (
        <button
          type="button"
          className="task-check"
          disabled={busy}
          aria-label={t('tasks.complete', { title: task.title })}
          onClick={() => onStep('complete')}
        />
      ) : (
        <span className={`task-check ${done ? 'checked' : ''}`} aria-hidden="true">
          {done ? '✓' : ''}
        </span>
      )}
      <div className="task-body">
        <div className="task-title">
          <b>{task.title}</b>
          {task.priority === 'High' && !done && <span className="pill warn">{t('tasks.urgent')}</span>}
          {task.status === 'AwaitingApproval' && (
            <span className="pill info">{task.canApprove ? t('tasks.awaitingYou') : t('tasks.awaiting')}</span>
          )}
        </div>
        {task.description && <p className="task-description">{task.description}</p>}
        {task.returnNote && task.status === 'Open' && (
          <p className="task-returned">{t('tasks.returned', { note: task.returnNote })}</p>
        )}
        <div className="task-meta">
          <span>{t(`departments.${task.department}`)}</span>
          <span>{task.assignee ? t('tasks.for', { name: task.assignee.name }) : t('tasks.unassigned')}</span>
          {task.dueOn && (
            <span className={task.overdue ? 'task-overdue' : undefined}>
              {task.overdue
                ? t('tasks.overdueSince', { date: formatDate(task.dueOn, lang) })
                : task.dueOn === todayIso()
                  ? t('tasks.dueToday')
                  : t('tasks.due', { date: formatDate(task.dueOn, lang) })}
            </span>
          )}
          {task.agent && <Link to={`/agents/${task.agent.id}`}>{task.agent.name}</Link>}
          {task.student && <Link to={`/students/${task.student.id}`}>{task.student.name}</Link>}
          <span className="muted">{t('tasks.by', { name: task.createdBy.name })}</span>
        </div>
      </div>
      <div className="task-actions">
        {task.canApprove && (
          <>
            <button type="button" className="btn sm primary" disabled={busy} onClick={() => onStep('approve')}>
              {t('tasks.approve')}
            </button>
            <button type="button" className="btn sm" disabled={busy} onClick={onReturn}>
              {t('tasks.return')}
            </button>
          </>
        )}
        {canReopen && (
          <button type="button" className="btn sm" disabled={busy} onClick={() => onStep('reopen')}>
            {t('tasks.reopen')}
          </button>
        )}
        {task.canEdit && (
          <>
            <button type="button" className="btn sm" aria-label={t('tasks.editNamed', { title: task.title })} onClick={onEdit}>
              {t('common.edit')}
            </button>
            <button type="button" className="btn sm danger" aria-label={t('tasks.deleteNamed', { title: task.title })} onClick={onDelete}>
              {t('common.delete')}
            </button>
          </>
        )}
      </div>
    </li>
  )
}
