import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useOwnerOptions } from '../../agents/api'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { formatDate } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useSetResponsible } from '../../students/api'
import type { StudentProfile } from '../../students/types'

/** Who the student is with, everyone who had them before, and giving them to someone else. */
export default function StudentResponsibleCard({ student: s }: { student: StudentProfile }) {
  const { t, i18n } = useTranslation()
  const [changing, setChanging] = useState(false)
  const rows = s.responsibles ?? []
  const date = (at: string) => formatDate(at, i18n.language, { withYear: true })

  return (
    <section className="card" aria-labelledby="student-responsible">
      <div className="pane-head">
        <h2 id="student-responsible">{t('students.responsible.title')}</h2>
        {s.canAssign && (
          <button type="button" className="btn sm" onClick={() => setChanging(true)}>
            {t(s.responsible ? 'students.responsible.change' : 'students.responsible.set')}
          </button>
        )}
      </div>
      <p>{s.responsible ? <b>{s.responsible.name}</b> : <span className="muted">{t('students.responsible.nobody')}</span>}</p>

      {/* The current one alone is already named above. */}
      {rows.some((r) => r.endedAt) && (
        <>
          <h3>{t('students.responsible.history')}</h3>
          <ol className="history">
            {rows.map((r) => (
              <li key={`${r.employee.id}-${r.startedAt}`}>
                <b>{r.employee.name}</b>{' '}
                <small className="muted">
                  {r.endedAt
                    ? t('agents.owner.period', { from: date(r.startedAt), to: date(r.endedAt) })
                    : t('agents.owner.since', { from: date(r.startedAt) })}
                  {r.setBy && ` · ${t('students.responsible.setBy', { name: r.setBy })}`}
                </small>
              </li>
            ))}
          </ol>
        </>
      )}

      {s.canAssign && <ResponsibleDialog student={s} open={changing} onClose={() => setChanging(false)} />}
    </section>
  )
}

function ResponsibleDialog({ student: s, open, onClose }: { student: StudentProfile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const people = useOwnerOptions(open)
  const save = useSetResponsible(s.id)
  const [userId, setUserId] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUserId('')
      setProblem(null)
    }
  }

  return (
    <Dialog
      open={open}
      title={t('students.responsible.title')}
      subtitle={t('students.responsible.hint')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={() =>
        save.mutate(userId === nobody ? null : userId, {
          onSuccess: onClose,
          onError: (err) => setProblem(refused(err, t, { userId: t('agents.owner.inactive') })),
        })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('students.responsible.employee')}</span>
        <select name="userId" required value={userId} onChange={(e) => setUserId(e.target.value)}>
          <option value="" disabled>
            {t('agents.owner.choose')}
          </option>
          {s.responsible && <option value={nobody}>{t('students.responsible.nobody')}</option>}
          {(people.data ?? [])
            .filter((p) => p.id !== s.responsible?.id)
            .map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
                {p.position ? ` · ${t(`positions.${p.position}`)}` : ''}
              </option>
            ))}
        </select>
      </label>
    </Dialog>
  )
}

const nobody = 'nobody'
