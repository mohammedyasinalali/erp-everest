import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, managerPositions, positions, type Position } from '../../auth/types'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { generatePassword, passwordProblems } from '../../lib/password'
import { useAvailableAgents, useCreateUser, useUpdateUser, type Language, type UserRow } from '../../users/api'

/** A company position, or an agent account. */
type Kind = Position | 'Agent'
const languages: Language[] = ['ar', 'en', 'tr']

/** Add a user (with a generated temporary password) or edit one when `user` is given. */
export default function UserFormDialog({
  open,
  user,
  isSelf,
  presetAgentId,
  onClose,
  onCreated,
}: {
  open: boolean
  user?: UserRow
  isSelf?: boolean
  presetAgentId?: string | null
  onClose: () => void
  onCreated?: (email: string, password: string) => void
}) {
  const { t } = useTranslation()
  const { state } = useAuth()
  // Manager and management accounts are the CEO's to give and change (the API refuses anyone else).
  const mayManageManagers = can(state.user, 'users.manage_managers')
  const creating = !user
  const create = useCreateUser()
  const update = useUpdateUser(user?.id ?? '')
  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState('')
  const [kind, setKind] = useState<Kind>('Employee')
  const [agentId, setAgentId] = useState('')
  const [language, setLanguage] = useState<Language>('ar')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  const [nameFromAgent, setNameFromAgent] = useState(true)
  const role = kind === 'Agent' ? 'Agent' : null
  const agents = useAvailableAgents(open && creating && role === 'Agent')

  // Fresh form each time it opens.
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setFullName(user?.fullName ?? '')
      setEmail(user?.email ?? '')
      setKind(user ? (user.role === 'Agent' ? 'Agent' : (user.position ?? 'Employee')) : presetAgentId ? 'Agent' : 'Employee')
      setAgentId(presetAgentId ?? '')
      setLanguage(user?.preferredLanguage ?? 'ar')
      setPassword(generatePassword())
      setNameFromAgent(true)
      setError(null)
    }
  }

  // An agent account takes the agent's name, unless the admin typed a different one.
  const selectedAgent = agents.data?.find((a) => a.id === agentId)
  if (creating && role === 'Agent' && nameFromAgent && selectedAgent && fullName !== selectedAgent.fullName) {
    setFullName(selectedAgent.fullName)
  }

  function onError(err: unknown) {
    if (err instanceof ApiError && err.status === 400) {
      const fields = Object.keys(err.errors).join(' ').toLowerCase()
      if (fields.includes('email') || fields.includes('username')) setError(t('users.errors.emailTaken'))
      else if (fields.includes('password')) setError(t('password.rules'))
      else if (fields.includes('agent')) setError(t('users.errors.agent'))
      else setError(t('users.errors.invalid'))
    } else if (err instanceof ApiError && err.code === 'ceo_only') {
      setError(t('users.errors.ceoOnly'))
    } else {
      setError(t('common.saveError'))
    }
  }

  function submit() {
    setError(null)
    if (creating) {
      if (role === 'Agent' && !agentId) return setError(t('users.errors.pickAgent'))
      if (passwordProblems(password).length > 0) return setError(t('password.rules'))
      create.mutate(
        {
          fullName: fullName.trim(),
          email: email.trim(),
          password,
          ...(kind === 'Agent' ? { role: 'Agent' as const } : { position: kind }),
          agentId: role === 'Agent' ? agentId : null,
          preferredLanguage: language,
        },
        { onSuccess: () => onCreated?.(email.trim(), password), onError },
      )
    } else {
      update.mutate(
        {
          fullName: fullName.trim(),
          email: email.trim(),
          ...(kind === 'Agent' ? { role: 'Agent' as const } : { position: kind }),
          preferredLanguage: language,
        },
        { onSuccess: onClose, onError },
      )
    }
  }

  const lockedByCeo = !mayManageManagers && !creating && managerPositions.includes(kind as Position)
  const roleLocked = !creating && (user?.role === 'Agent' || isSelf || lockedByCeo)
  const choices: Kind[] = [
    ...positions.filter((p) => mayManageManagers || !managerPositions.includes(p) || p === kind),
    ...(creating || user?.role === 'Agent' ? (['Agent'] as const) : []),
  ]

  return (
    <Dialog
      open={open}
      title={creating ? t('users.form.addTitle') : t('users.form.editTitle')}
      submitLabel={creating ? t('users.form.create') : t('common.save')}
      submitting={create.isPending || update.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <label className="field">
        <span>{t('users.form.position')}</span>
        <select value={kind} disabled={roleLocked} onChange={(e) => setKind(e.target.value as Kind)}>
          {choices.map((k) => (
            <option key={k} value={k}>
              {k === 'Agent' ? t('users.form.agentAccount') : t(`positions.${k}`)}
            </option>
          ))}
        </select>
        {roleLocked && (
          <small className="muted">
            {isSelf ? t('users.form.ownRole') : lockedByCeo ? t('users.errors.ceoOnly') : t('users.form.agentRole')}
          </small>
        )}
      </label>

      {creating && role === 'Agent' && (
        <label className="field">
          <span>{t('users.form.agent')}</span>
          <select required value={agentId} onChange={(e) => setAgentId(e.target.value)}>
            <option value="" disabled>
              {agents.isLoading ? t('common.loading') : t('users.form.pickAgent')}
            </option>
            {agents.data?.map((a) => (
              <option key={a.id} value={a.id}>
                {a.fullName} · {a.city}
                {a.status === 'Suspended' ? ` (${t('agents.status.Suspended')})` : ''}
              </option>
            ))}
          </select>
          {agents.data?.length === 0 && <small className="muted">{t('users.form.noAgents')}</small>}
        </label>
      )}

      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input
          required
          maxLength={200}
          value={fullName}
          onChange={(e) => {
            setNameFromAgent(false)
            setFullName(e.target.value)
          }}
        />
      </label>
      <label className="field">
        <span>{t('auth.email')}</span>
        <input
          required
          type="email"
          dir="ltr"
          maxLength={254}
          autoComplete="off"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
        />
      </label>
      <label className="field">
        <span>{t('users.form.language')}</span>
        <select value={language} onChange={(e) => setLanguage(e.target.value as Language)}>
          {languages.map((l) => (
            <option key={l} value={l}>
              {t(`users.languages.${l}`)}
            </option>
          ))}
        </select>
      </label>

      {creating && (
        <div className="field">
          <span id="temp-label">{t('users.form.tempPassword')}</span>
          <div style={{ display: 'flex', gap: 10 }}>
            <input
              aria-labelledby="temp-label"
              dir="ltr"
              required
              minLength={10}
              autoComplete="off"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              style={{ flex: 1, minWidth: 0, fontFamily: 'ui-monospace, monospace' }}
            />
            <button type="button" className="btn" onClick={() => setPassword(generatePassword())}>
              {t('users.form.generate')}
            </button>
          </div>
          <small className="muted">{t('users.form.tempHint')}</small>
        </div>
      )}
    </Dialog>
  )
}
