import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { agentKeys, useSaveAgent } from '../../agents/api'
import type { AgentProfile, SaveAgentRequest } from '../../agents/types'
import Dialog from '../../components/Dialog'
import LogoField from '../../components/LogoField'
import { saveLogo, type LogoChange } from '../../lib/logos'
import { ApiError } from '../../lib/api'

function emptyForm(agent?: AgentProfile): Record<keyof SaveAgentRequest, string> {
  return {
    fullName: agent?.fullName ?? '',
    country: agent?.country ?? '',
    city: agent?.city ?? '',
    phone: agent?.phone ?? '',
    email: agent?.email ?? '',
    contractStartsOn: agent?.contractStartsOn ?? '',
    contractEndsOn: agent?.contractEndsOn ?? '',
    notes: agent?.notes ?? '',
  }
}

/** Add a new agent, or edit one when `agent` is given. */
export default function AgentFormDialog({
  open,
  agent,
  onClose,
  onSaved,
}: {
  open: boolean
  agent?: AgentProfile
  onClose: () => void
  onSaved: (agent: AgentProfile) => void
}) {
  const { t } = useTranslation()
  const save = useSaveAgent(agent?.id)
  const [form, setForm] = useState(() => emptyForm(agent))
  const [wasOpen, setWasOpen] = useState(open)
  const [error, setError] = useState<string | null>(null)
  const [logo, setLogo] = useState<LogoChange>({ kind: 'keep' })
  const [savingLogo, setSavingLogo] = useState(false)
  const client = useQueryClient()

  // Reset the form each time the dialog opens.
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(emptyForm(agent))
      setError(null)
      setLogo({ kind: 'keep' })
    }
  }

  const set = (key: keyof SaveAgentRequest) => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [key]: e.target.value }))

  function submit() {
    if (form.contractStartsOn && form.contractEndsOn && form.contractEndsOn < form.contractStartsOn) {
      setError(t('agents.form.contractDatesError'))
      return
    }
    const orNull = (v: string) => (v.trim() ? v.trim() : null)
    save.mutate(
      {
        fullName: form.fullName.trim(),
        country: form.country.trim(),
        city: form.city.trim(),
        phone: form.phone.trim(),
        email: orNull(form.email),
        contractStartsOn: orNull(form.contractStartsOn),
        contractEndsOn: orNull(form.contractEndsOn),
        notes: orNull(form.notes),
      },
      {
        // The logo needs the agent's id, so it's saved once the agent is.
        onSuccess: async (saved) => {
          setSavingLogo(true)
          try {
            await saveLogo(`/agents/${saved.id}/logo`, logo)
            if (logo.kind !== 'keep') await client.invalidateQueries({ queryKey: agentKeys.all })
            onSaved(saved)
          } catch {
            setError(t('logo.saveError'))
          } finally {
            setSavingLogo(false)
          }
        },
        onError: (err) =>
          setError(err instanceof ApiError && err.status === 400 ? t('agents.form.invalid') : t('common.saveError')),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={agent ? t('agents.form.editTitle') : t('agents.form.addTitle')}
      submitLabel={t('common.save')}
      submitting={save.isPending || savingLogo}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.country')}</span>
          <input required maxLength={100} value={form.country} onChange={set('country')} />
        </label>
        <label className="field">
          <span>{t('agents.form.city')}</span>
          <input required maxLength={100} value={form.city} onChange={set('city')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.phone')}</span>
          <input required dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
        </label>
        <label className="field">
          <span>{t('agents.form.email')}</span>
          <input dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.contractStartsOn')}</span>
          <input type="date" value={form.contractStartsOn} onChange={set('contractStartsOn')} />
        </label>
        <label className="field">
          <span>{t('agents.form.contractEndsOn')}</span>
          <input type="date" value={form.contractEndsOn} onChange={set('contractEndsOn')} />
        </label>
      </div>
      <LogoField currentUrl={agent?.hasLogo ? `/api/agents/${agent.id}/logo` : null} change={logo} onChange={setLogo} />
      <label className="field">
        <span>{t('agents.form.notes')}</span>
        <textarea maxLength={4000} value={form.notes} onChange={set('notes')} />
      </label>
    </Dialog>
  )
}
