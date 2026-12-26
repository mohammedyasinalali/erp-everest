import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { marketName, useMarkets } from '../../agents/markets'
import { can, managerPositions, positions, roleOf, type Position } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { generatePassword, passwordProblems } from '../../lib/password'
import { refused } from '../../lib/refusal'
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
  const { t, i18n } = useTranslation()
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
  const [marketIds, setMarketIds] = useState<string[]>([])
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  const [nameFromAgent, setNameFromAgent] = useState(true)
  const role = kind === 'Agent' ? 'Agent' : null
  const agents = useAvailableAgents(open && creating && role === 'Agent')
  // Management sees every market, and an agent only their own students: markets are for the rest of the staff.
  const byMarket = kind !== 'Agent' && roleOf(kind) === 'Staff'
  const markets = useMarkets({ enabled: open && byMarket })
  const marketChoices = (markets.data ?? []).filter(
    (m) => (m.isActive || marketIds.includes(m.id)) && !(m.isFounder && kind === 'MarketManager'),
  )
  // Sent once the list has loaded; before that nothing is known to be chosen, and what the account has stays.
  const chosenMarkets = marketIds.filter((id) => marketChoices.some((m) => m.id === id))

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
      setMarketIds(user?.markets?.map((m) => m.id) ?? [])
      setNameFromAgent(true)
      setProblem(null)
    }
  }

  // An agent's first account takes the agent's name, unless the admin typed a different one; the next are its staff's.
  const selectedAgent = agents.data?.find((a) => a.id === agentId)
  if (creating && role === 'Agent' && nameFromAgent && selectedAgent?.logins === 0 && fullName !== selectedAgent.fullName) {
    setFullName(selectedAgent.fullName)
  }

  function onError(err: unknown) {
    setProblem(
      err instanceof ApiError && err.code === 'ceo_only'
        ? { text: t('users.errors.ceoOnly') }
        : refused(err, t, {
            email: t('users.errors.emailTaken'),
            password: t('password.rules'),
            agentId: t('users.errors.agent'),
            position: t('users.errors.lastAdmin'),
            marketIds: t('users.errors.markets'),
          }),
    )
  }

  function submit() {
    setProblem(null)
    if (creating) {
      create.mutate(
        {
          fullName: fullName.trim(),
          email: email.trim(),
          password,
          ...(kind === 'Agent' ? { role: 'Agent' as const } : { position: kind }),
          agentId: role === 'Agent' ? agentId : null,
          preferredLanguage: language,
          ...(byMarket && markets.data && { marketIds: chosenMarkets }),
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
          ...(byMarket && markets.data && { marketIds: chosenMarkets }),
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
      check={() => ({
        password: creating && passwordProblems(password).length > 0 && t('password.rules'),
        marketIds: kind === 'MarketManager' && markets.data !== undefined && chosenMarkets.length === 0 && t('users.errors.marketNeeded'),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {roleLocked ? (
        // One's own position, a manager's (the CEO's call) and an agent account's aren't changed here: just shown.
        <div className="field">
          <span>{t('users.form.position')}</span>
          <p className="field-text">{kind === 'Agent' ? t('users.form.agentAccount') : t(`positions.${kind}`)}</p>
        </div>
      ) : (
        <label className="field">
          <span>{t('users.form.position')}</span>
          <select name="position" value={kind} onChange={(e) => setKind(e.target.value as Kind)}>
            {choices.map((k) => (
              <option key={k} value={k}>
                {k === 'Agent' ? t('users.form.agentAccount') : t(`positions.${k}`)}
              </option>
            ))}
          </select>
        </label>
      )}

      {byMarket && marketChoices.length > 0 && (
        <fieldset className="field">
          <legend>{t('markets.title')}</legend>
          <div className="checks stack">
            {marketChoices.map((m) => (
              <label key={m.id}>
                <input
                  name="marketIds"
                  type="checkbox"
                  checked={marketIds.includes(m.id)}
                  onChange={(e) => setMarketIds(e.target.checked ? [...marketIds, m.id] : marketIds.filter((id) => id !== m.id))}
                />
                {marketName(m, i18n.language)}
              </label>
            ))}
          </div>
          <small className="muted">{t('users.form.marketsHint')}</small>
        </fieldset>
      )}

      {creating && role === 'Agent' && (
        <label className="field">
          <span>{t('users.form.agent')}</span>
          <select name="agentId" required value={agentId} onChange={(e) => setAgentId(e.target.value)}>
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
          {!!selectedAgent?.logins && <small className="muted">{t('users.form.agentHasLogins', { count: selectedAgent.logins })}</small>}
        </label>
      )}

      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input
          name="fullName"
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
          name="email"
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
        <select name="preferredLanguage" value={language} onChange={(e) => setLanguage(e.target.value as Language)}>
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
              name="password"
              aria-labelledby="temp-label"
              dir="ltr"
              required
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
