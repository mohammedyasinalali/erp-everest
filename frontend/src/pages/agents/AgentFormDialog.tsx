import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { agentKeys, useAgents, useOwnerOptions, useSaveAgent } from '../../agents/api'
import { marketName, useMarkets } from '../../agents/markets'
import type { AgentProfile, SaveAgentRequest } from '../../agents/types'
import { useAuth } from '../../auth/context'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import LogoField from '../../components/LogoField'
import { saveLogo, type LogoChange } from '../../lib/logos'
import { refused } from '../../lib/refusal'

function emptyForm(agent?: AgentProfile): Record<keyof SaveAgentRequest, string> {
  return {
    marketId: agent?.market?.id ?? '',
    ownerId: '',
    parentId: agent?.parent?.id ?? '',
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
  const { t, i18n } = useTranslation()
  const save = useSaveAgent(agent?.id)
  const [form, setForm] = useState(() => emptyForm(agent))
  const [wasOpen, setWasOpen] = useState(open)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [logo, setLogo] = useState<LogoChange>({ kind: 'keep' })
  const [savingLogo, setSavingLogo] = useState(false)
  const client = useQueryClient()
  const user = useAuth().state.user
  // Adding: into one of the user's own markets, without choosing when there is only one.
  // Editing: only the CEO and deputy move an agent to another market.
  const editsMarket = !agent || agent.canChangeMarket
  const markets = useMarkets({ enabled: open && editsMarket })
  const choices = (markets.data ?? []).filter((m) => m.canAddAgents || m.id === agent?.market?.id)
  const only = !agent && choices.length === 1 ? choices[0] : null
  const shownMarket = only ?? agent?.market
  const owners = useOwnerOptions(open && !agent)
  // An agent with sub-agents stays a main one: it goes one level only.
  const hasSubAgents = (agent?.subAgents.length ?? 0) > 0
  const agents = useAgents('All', '', { enabled: open && !hasSubAgents })
  const parents = (agents.data ?? []).filter((a) => !a.limited && !a.parent && a.id !== agent?.id)

  // Reset the form each time the dialog opens.
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm(emptyForm(agent))
      setProblem(null)
      setLogo({ kind: 'keep' })
    }
  }

  const set = (key: keyof SaveAgentRequest) => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [key]: e.target.value }))

  function submit() {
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
        marketId: !editsMarket ? undefined : (only?.id ?? (form.marketId || null)),
        ownerId: agent ? undefined : form.ownerId || null,
        parentId: form.parentId || null,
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
            setProblem({ text: t('logo.saveError') })
          } finally {
            setSavingLogo(false)
          }
        },
        onError: (err) =>
          setProblem(
            refused(err, t, {
              email: t('form.badEmail'),
              contractEndsOn: t('agents.form.contractDatesError'),
              marketId: t('markets.notYours'),
              ownerId: t('agents.owner.inactive'),
              parentId: t('agents.sub.refused'),
            }),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={agent ? t('agents.form.editTitle') : t('agents.form.addTitle')}
      submitLabel={t('common.save')}
      submitting={save.isPending || savingLogo}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input name="fullName" required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.country')}</span>
          <input name="country" required maxLength={100} value={form.country} onChange={set('country')} />
        </label>
        <label className="field">
          <span>{t('agents.form.city')}</span>
          <input name="city" required maxLength={100} value={form.city} onChange={set('city')} />
        </label>
      </div>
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
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.contractStartsOn')}</span>
          <input name="contractStartsOn" type="date" value={form.contractStartsOn} onChange={set('contractStartsOn')} />
        </label>
        <label className="field">
          <span>{t('agents.form.contractEndsOn')}</span>
          <input name="contractEndsOn" type="date" min={form.contractStartsOn} value={form.contractEndsOn} onChange={set('contractEndsOn')} />
        </label>
      </div>
      <div className="field-row">
        {editsMarket && !only ? (
          <label className="field">
            <span>{t('markets.one')}</span>
            {/* An agent from before the markets may still have none; a new one always goes into one. */}
            <select name="marketId" required={!agent || agent.market !== null} value={form.marketId} onChange={set('marketId')}>
              <option value="" disabled={agent?.market !== null && !!agent}>
                {agent && !agent.market ? t('markets.none') : t('agents.owner.choose')}
              </option>
              {choices.map((m) => (
                <option key={m.id} value={m.id}>
                  {marketName(m, i18n.language)}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <div className="field">
            <span>{t('markets.one')}</span>
            <p className="field-text">{shownMarket ? marketName(shownMarket, i18n.language) : t('markets.none')}</p>
          </div>
        )}
        {!agent && (
          <label className="field">
            <span>{t('agents.owner.owner')}</span>
            <select name="ownerId" value={form.ownerId} onChange={set('ownerId')}>
              <option value="">{t('agents.owner.me')}</option>
              {(owners.data ?? [])
                .filter((o) => o.id !== user?.id)
                .map((o) => (
                  <option key={o.id} value={o.id}>
                    {o.name}
                  </option>
                ))}
            </select>
          </label>
        )}
      </div>
      {!hasSubAgents && (
        <label className="field">
          <span>{t('agents.sub.under')}</span>
          <select name="parentId" value={form.parentId} onChange={set('parentId')}>
            <option value="">{t('agents.sub.main')}</option>
            {agent?.parent && !parents.some((a) => a.id === agent.parent?.id) && (
              <option value={agent.parent.id}>{agent.parent.name}</option>
            )}
            {parents.map((a) => (
              <option key={a.id} value={a.id}>
                {a.fullName}
              </option>
            ))}
          </select>
          <small className="muted">{t('agents.sub.hint')}</small>
        </label>
      )}
      <LogoField currentUrl={agent?.hasLogo ? `/api/agents/${agent.id}/logo` : null} change={logo} onChange={setLogo} />
      <label className="field">
        <span>{t('agents.form.notes')}</span>
        <textarea name="notes" maxLength={4000} value={form.notes} onChange={set('notes')} />
      </label>
    </Dialog>
  )
}
