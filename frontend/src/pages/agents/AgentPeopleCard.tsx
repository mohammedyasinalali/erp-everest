import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { useRemoveContact, useSaveContact } from '../../agents/api'
import type { AgentContact, AgentProfile } from '../../agents/types'
import ContactButtons from '../../components/ContactButtons'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { refused } from '../../lib/refusal'

/**
 * The people who work for the agent, their sign-ins and the agents under it (R03-01). None of the people has an account
 * of their own, and a sub-agent's is never added to this one's.
 */
export default function AgentPeopleCard({ agent, mayManage }: { agent: AgentProfile; mayManage: boolean }) {
  const { t } = useTranslation()
  const [editing, setEditing] = useState<AgentContact | 'new' | null>(null)
  const [removing, setRemoving] = useState<AgentContact | null>(null)

  return (
    <section className="card" aria-labelledby="agent-people">
      <div className="pane-head">
        <h2 id="agent-people">{t('agents.people.title')}</h2>
        {mayManage && (
          <button type="button" className="btn sm" onClick={() => setEditing('new')}>
            + {t('agents.people.add')}
          </button>
        )}
      </div>
      {agent.contacts.length === 0 ? (
        <p className="muted">{t('agents.people.none')}</p>
      ) : (
        <ul className="people">
          {agent.contacts.map((c) => (
            <li key={c.id}>
              <span>
                <b>{c.fullName}</b>
                {c.jobTitle && <small className="muted"> · {c.jobTitle}</small>}
              </span>
              <span className="phone-line">
                <span dir="ltr">{c.phone}</span>
                <ContactButtons phone={c.phone} name={c.fullName} />
              </span>
              {c.email && <span dir="ltr">{c.email}</span>}
              {mayManage && (
                <span className="actions">
                  <button type="button" className="btn sm" aria-label={t('agents.people.editOne', { name: c.fullName })} onClick={() => setEditing(c)}>
                    {t('common.edit')}
                  </button>
                  <button type="button" className="btn sm danger" aria-label={t('agents.people.removeOne', { name: c.fullName })} onClick={() => setRemoving(c)}>
                    {t('common.delete')}
                  </button>
                </span>
              )}
            </li>
          ))}
        </ul>
      )}

      {agent.logins.length > 0 && (
        <>
          <h3>{t('agents.people.logins')}</h3>
          <ul className="people">
            {agent.logins.map((l) => (
              <li key={l.id}>
                <span>{l.fullName}</span>
                <span dir="ltr">{l.email}</span>
                {!l.isActive && <span className="pill muted">{t('agents.people.loginOff')}</span>}
              </li>
            ))}
          </ul>
        </>
      )}

      {agent.subAgents.length > 0 && (
        <>
          <h3>{t('agents.sub.title')}</h3>
          <p className="muted">{t('agents.sub.hint')}</p>
          <ul className="people">
            {agent.subAgents.map((s) => (
              <li key={s.id}>
                <Link to={`/agents/${s.id}`}>{s.fullName}</Link>
                <span className="muted">{t('agents.sub.students', { count: s.studentCount })}</span>
                {s.status === 'Suspended' && <span className="pill muted">{t('agents.status.Suspended')}</span>}
              </li>
            ))}
          </ul>
        </>
      )}

      <ContactDialog agentId={agent.id} contact={editing} onClose={() => setEditing(null)} />
      <RemoveDialog agentId={agent.id} contact={removing} onClose={() => setRemoving(null)} />
    </section>
  )
}

const empty = { fullName: '', jobTitle: '', phone: '', email: '' }

function ContactDialog({ agentId, contact, onClose }: { agentId: string; contact: AgentContact | 'new' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSaveContact(agentId)
  const [form, setForm] = useState(empty)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState(contact)
  if (contact !== shown) {
    setShown(contact)
    if (contact) {
      setForm(contact === 'new' ? empty : { ...empty, ...contact, jobTitle: contact.jobTitle ?? '', email: contact.email ?? '' })
      setProblem(null)
    }
  }
  const set = (key: keyof typeof empty) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))

  return (
    <Dialog
      open={contact !== null}
      title={contact === 'new' ? t('agents.people.add') : t('agents.people.edit')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={() =>
        save.mutate(
          {
            id: contact && contact !== 'new' ? contact.id : undefined,
            fullName: form.fullName.trim(),
            jobTitle: form.jobTitle.trim() || null,
            phone: form.phone.trim(),
            email: form.email.trim() || null,
          },
          { onSuccess: onClose, onError: (err) => setProblem(refused(err, t, { email: t('form.badEmail') })) },
        )
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input name="fullName" required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
      <label className="field">
        <span>{t('agents.people.jobTitle')}</span>
        <input name="jobTitle" maxLength={100} value={form.jobTitle} onChange={set('jobTitle')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.phone')}</span>
          <input name="phone" required dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
        </label>
        <label className="field">
          <span>{t('agents.form.email')}</span>
          <input name="email" dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
        </label>
      </div>
    </Dialog>
  )
}

function RemoveDialog({ agentId, contact, onClose }: { agentId: string; contact: AgentContact | null; onClose: () => void }) {
  const { t } = useTranslation()
  const remove = useRemoveContact(agentId)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const close = () => {
    setProblem(null)
    onClose()
  }
  return (
    <Dialog
      open={contact !== null}
      title={t('agents.people.removeTitle', { name: contact?.fullName ?? '' })}
      submitLabel={t('common.delete')}
      submitting={remove.isPending}
      problem={problem}
      danger
      onSubmit={() => contact && remove.mutate(contact.id, { onSuccess: close, onError: () => setProblem({ text: t('common.saveError') }) })}
      onClose={close}
    />
  )
}
