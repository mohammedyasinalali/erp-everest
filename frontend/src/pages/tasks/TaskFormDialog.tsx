import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../../agents/api'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { refused } from '../../lib/refusal'
import { useStudents } from '../../students/api'
import { useAssignees, useSaveTask } from '../../tasks/api'
import { departmentList, type Department, type TaskRow } from '../../tasks/types'

type Subject = 'none' | 'student' | 'agent'

/** Add a task, or edit one when `task` is given. */
export default function TaskFormDialog({
  open,
  task,
  about,
  onClose,
}: {
  open: boolean
  task?: TaskRow
  /** A new task about this student or agent (from their page). */
  about?: { kind: 'student' | 'agent'; id: string; name: string }
  onClose: () => void
}) {
  const { t } = useTranslation()
  const user = useAuth().state.user
  // The managers give tasks to others; everyone else writes reminders for themselves only.
  const mayAssign = user?.role === 'Admin' || can(user, 'tasks.assign')
  const save = useSaveTask(task?.id)
  // The pickers' lists only load once the dialog opens: it sits closed on every student and agent page.
  const assignees = useAssignees({ enabled: open && mayAssign })
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [assigneeId, setAssigneeId] = useState('')
  const [department, setDepartment] = useState<Department>('Agents')
  const [dueOn, setDueOn] = useState('')
  const [urgent, setUrgent] = useState(false)
  const [approval, setApproval] = useState(false)
  const [subject, setSubject] = useState<Subject>('none')
  const [subjectId, setSubjectId] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  const agents = useAgents('All', '', { enabled: open })
  const students = useStudents('All', '', { enabled: open })

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setTitle(task?.title ?? '')
      setDescription(task?.description ?? '')
      setAssigneeId(task?.assignee?.id ?? '')
      setDepartment(task?.department ?? (about?.kind === 'student' ? 'Admissions' : 'Agents'))
      setDueOn(task?.dueOn ?? '')
      setUrgent(task?.priority === 'High')
      setApproval(task?.requiresApproval ?? false)
      setSubject(task?.student ? 'student' : task?.agent ? 'agent' : (about?.kind ?? 'none'))
      setSubjectId(task?.student?.id ?? task?.agent?.id ?? about?.id ?? '')
      setProblem(null)
    }
  }

  function submit() {
    setProblem(null)
    save.mutate(
      {
        title: title.trim(),
        description: description.trim() || null,
        department,
        assigneeId: mayAssign ? assigneeId || null : (user?.id ?? null),
        dueOn: dueOn || null,
        priority: urgent ? 'High' : 'Normal',
        requiresApproval: mayAssign && approval,
        studentId: subject === 'student' ? subjectId : null,
        agentId: subject === 'agent' ? subjectId : null,
      },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            refused(err, t, {
              assigneeId: t('tasks.form.badAssignee'),
              studentId: t('tasks.form.badSubject'),
              agentId: t('tasks.form.badSubject'),
              // Finished meanwhile.
              task: t('tasks.changed'),
            }),
          ),
      },
    )
  }

  const loaded =
    subject === 'agent'
      ? (agents.data ?? []).map((a) => ({ id: a.id, name: a.fullName }))
      : (students.data ?? []).map((s) => ({ id: s.id, name: s.fullName }))
  const subjects = about && about.kind === subject && !loaded.some((s) => s.id === about.id) ? [about, ...loaded] : loaded

  return (
    <Dialog
      open={open}
      title={task ? t('tasks.form.editTitle') : t('tasks.form.addTitle')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('tasks.form.title')}</span>
        <input name="title" required maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('tasks.form.description')}</span>
        <textarea name="description" maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <div className="field-row">
        {mayAssign ? (
          <label className="field">
            <span>{t('tasks.form.assignee')}</span>
            <select name="assigneeId" value={assigneeId} onChange={(e) => setAssigneeId(e.target.value)}>
              <option value="">{t('tasks.form.nobody')}</option>
              {(assignees.data ?? []).map((u) => (
                <option key={u.id} value={u.id}>
                  {u.name}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <label className="field">
            <span id="task-for-me-label">{t('tasks.form.assignee')}</span>
            <input
              name="assigneeId"
              readOnly
              value={t('tasks.form.forMe')}
              aria-labelledby="task-for-me-label"
              aria-describedby="task-for-me"
            />
            <small id="task-for-me" className="muted">
              {t('tasks.form.forMeHint')}
            </small>
          </label>
        )}
        <label className="field">
          <span>{t('tasks.form.department')}</span>
          <select name="department" value={department} onChange={(e) => setDepartment(e.target.value as Department)}>
            {departmentList.map((d) => (
              <option key={d} value={d}>
                {t(`departments.${d}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('tasks.form.dueOn')}</span>
          <input name="dueOn" type="date" value={dueOn} onChange={(e) => setDueOn(e.target.value)} />
        </label>
        <div className="field checks">
          <label>
            <input name="priority" type="checkbox" checked={urgent} onChange={(e) => setUrgent(e.target.checked)} /> {t('tasks.urgent')}
          </label>
        </div>
      </div>
      {mayAssign && (
        <div className="field checks" style={{ paddingTop: 0 }}>
          <label>
            <input name="requiresApproval" type="checkbox" checked={approval} onChange={(e) => setApproval(e.target.checked)} />{' '}
            {t('tasks.form.approval')}
          </label>
        </div>
      )}
      <div className="field-row">
        <label className="field">
          <span>{t('tasks.form.subject')}</span>
          <select
            name="subject"
            value={subject}
            onChange={(e) => {
              setSubject(e.target.value as Subject)
              setSubjectId('')
            }}
          >
            <option value="none">{t('tasks.form.subjectNone')}</option>
            <option value="student">{t('tasks.form.subjectStudent')}</option>
            <option value="agent">{t('tasks.form.subjectAgent')}</option>
          </select>
        </label>
        {subject !== 'none' && (
          <label className="field">
            <span>{subject === 'agent' ? t('tasks.form.subjectAgent') : t('tasks.form.subjectStudent')}</span>
            <select
              name={subject === 'agent' ? 'agentId' : 'studentId'}
              required
              value={subjectId}
              onChange={(e) => setSubjectId(e.target.value)}
            >
              <option value="" disabled>
                {t('programs.choose')}
              </option>
              {subjects.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
    </Dialog>
  )
}
