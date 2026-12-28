import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAgentRates, useRemoveRate, useSaveRate, useUniversityPrograms } from '../../agents/api'
import { useRateText } from '../../agents/agreedShare'
import { agentRateKinds, type AgentProfile, type AgentRate, type AgentRateKind } from '../../agents/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { currencies, formatDate, parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useUniversities } from '../../students/api'

/**
 * The agent's own commission table. Nothing here is shared between agents: the same university and program can pay two
 * agents differently. The most specific line in force on the registration's day decides what the share is compared with.
 */
export default function AgentRatesCard({ agent, mayManage }: { agent: AgentProfile; mayManage: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const rates = useAgentRates(agent.id, true)
  const text = useRateText()
  const [editing, setEditing] = useState<AgentRate | 'new' | null>(null)
  const [removing, setRemoving] = useState<AgentRate | null>(null)
  const today = todayIso()
  const scope = (r: AgentRate) =>
    r.program ? `${r.university!.name} · ${r.program.name}` : (r.university?.name ?? t('agents.rates.allUniversities'))

  return (
    <section className="card" aria-labelledby="agent-rates">
      <div className="pane-head">
        <h2 id="agent-rates">{t('agents.rates.title')}</h2>
        {mayManage && (
          <button type="button" className="btn sm" onClick={() => setEditing('new')}>
            + {t('agents.rates.add')}
          </button>
        )}
      </div>
      <p className="muted">{t('agents.rates.hint')}</p>
      <QueryState query={rates}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="muted">{t('agents.rates.none')}</p>
          ) : (
            <ul className="people">
              {rows.map((r) => (
                <li key={r.id}>
                  <span>
                    <b dir="auto">{scope(r)}</b>
                  </span>
                  <span>{text(r)}</span>
                  <span className="muted">
                    {t('agents.rates.from', { date: formatDate(r.startsOn, lang, { withYear: true }) })}
                    {r.endsOn && ` · ${t('agents.rates.until', { date: formatDate(r.endsOn, lang, { withYear: true }) })}`}
                  </span>
                  {r.endsOn && r.endsOn < today && <span className="pill muted">{t('agents.rates.ended')}</span>}
                  {r.startsOn > today && <span className="pill muted">{t('agents.rates.upcoming')}</span>}
                  {r.note && (
                    <small className="muted" dir="auto">
                      {r.note}
                    </small>
                  )}
                  {mayManage && (
                    <span className="actions">
                      <button type="button" className="btn sm" aria-label={t('agents.rates.editOne', { what: scope(r) })} onClick={() => setEditing(r)}>
                        {t('common.edit')}
                      </button>
                      <button type="button" className="btn sm danger" aria-label={t('agents.rates.removeOne', { what: scope(r) })} onClick={() => setRemoving(r)}>
                        {t('common.delete')}
                      </button>
                    </span>
                  )}
                </li>
              ))}
            </ul>
          )
        }
      </QueryState>

      {mayManage && (
        <>
          <RateDialog agentId={agent.id} rate={editing} onClose={() => setEditing(null)} />
          <RemoveDialog agentId={agent.id} rate={removing} what={removing ? scope(removing) : ''} onClose={() => setRemoving(null)} />
        </>
      )}
    </section>
  )
}

const empty = {
  universityId: '',
  programId: '',
  kind: 'Fixed' as AgentRateKind,
  value: '',
  currency: 'USD' as Currency,
  startsOn: '',
  endsOn: '',
  note: '',
}

function RateDialog({ agentId, rate, onClose }: { agentId: string; rate: AgentRate | 'new' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSaveRate(agentId)
  const universities = useUniversities()
  const [form, setForm] = useState(empty)
  const [search, setSearch] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState(rate)
  if (rate !== shown) {
    setShown(rate)
    if (rate) {
      setForm(
        rate === 'new'
          ? { ...empty, startsOn: todayIso() }
          : {
              universityId: rate.university?.id ?? '',
              programId: rate.program?.id ?? '',
              kind: rate.kind,
              value: String(rate.value),
              currency: rate.currency ?? 'USD',
              startsOn: rate.startsOn,
              endsOn: rate.endsOn ?? '',
              note: rate.note ?? '',
            },
      )
      setSearch('')
      setProblem(null)
    }
  }
  const programs = useUniversityPrograms(form.universityId, search, rate !== null)
  const set = (key: keyof typeof empty) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))
  const options = programs.data?.items ?? []
  // The line's own program stays a choice when the list was narrowed past it.
  const kept = rate && rate !== 'new' && rate.program && rate.university?.id === form.universityId && !options.some((p) => p.id === rate.program!.id) ? rate.program : null
  const fixed = form.kind === 'Fixed'
  const value = parseAmount(form.value)

  return (
    <Dialog
      open={rate !== null}
      title={rate === 'new' ? t('agents.rates.add') : t('agents.rates.edit')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      check={() => ({
        value: !value ? t('form.amount') : !fixed && value > 100 && t('agents.rates.percentMax'),
        endsOn: form.endsOn !== '' && form.endsOn < form.startsOn && t('agents.rates.endsBeforeStart'),
      })}
      onSubmit={() =>
        save.mutate(
          {
            id: rate && rate !== 'new' ? rate.id : undefined,
            universityId: form.universityId || null,
            programId: form.universityId && form.programId ? form.programId : null,
            kind: form.kind,
            value: value!,
            currency: fixed ? form.currency : null,
            startsOn: form.startsOn,
            endsOn: form.endsOn || null,
            note: form.note.trim() || null,
          },
          {
            onSuccess: onClose,
            onError: (err) =>
              setProblem(refused(err, t, { universityId: t('form.needsChoice'), programId: t('form.needsChoice'), endsOn: t('agents.rates.endsBeforeStart') })),
          },
        )
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('agents.rates.university')}</span>
        <select
          name="universityId"
          value={form.universityId}
          onChange={(e) => {
            setForm((f) => ({ ...f, universityId: e.target.value, programId: '' }))
            setSearch('')
          }}
        >
          <option value="">{t('agents.rates.allUniversities')}</option>
          {(universities.data ?? []).map((u) => (
            <option key={u.id} value={u.id}>
              {u.name}
            </option>
          ))}
        </select>
      </label>
      {form.universityId !== '' && (
        <>
          {(search !== '' || (programs.data && programs.data.total > programs.data.items.length)) && (
            <label className="field">
              <span>{t('agents.rates.programSearch')}</span>
              <input name="programSearch" type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
            </label>
          )}
          <label className="field">
            <span>{t('agents.rates.program')}</span>
            <select name="programId" value={form.programId} onChange={set('programId')}>
              <option value="">{t('agents.rates.allPrograms')}</option>
              {kept && <option value={kept.id}>{kept.name}</option>}
              {options.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name} · {t(`programs.degrees.${p.degree}`)} · {t(`programs.languages.${p.language}`)}
                </option>
              ))}
            </select>
          </label>
        </>
      )}
      <label className="field">
        <span>{t('agents.rates.kind')}</span>
        <select name="kind" value={form.kind} onChange={set('kind')}>
          {agentRateKinds.map((k) => (
            <option key={k} value={k}>
              {t(`agents.rates.kinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      <div className="field">
        <span id="rate-value">{fixed ? t('agents.rates.amount') : t('agents.rates.percent')}</span>
        <div className="money-input">
          <input
            name="value"
            required
            aria-labelledby="rate-value"
            dir="ltr"
            type="number"
            inputMode="decimal"
            min="0.01"
            step="0.01"
            value={form.value}
            onChange={set('value')}
          />
          {fixed && (
            <select name="currency" aria-label={t('upload.currency')} value={form.currency} onChange={set('currency')}>
              {currencies.map((c) => (
                <option key={c}>{c}</option>
              ))}
            </select>
          )}
        </div>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.rates.startsOn')}</span>
          <input name="startsOn" type="date" required value={form.startsOn} onChange={set('startsOn')} />
        </label>
        <label className="field">
          <span>{t('agents.rates.endsOn')}</span>
          <input name="endsOn" type="date" min={form.startsOn} value={form.endsOn} onChange={set('endsOn')} />
        </label>
      </div>
      <label className="field">
        <span>{t('agents.rates.note')}</span>
        <textarea name="note" rows={2} maxLength={500} value={form.note} onChange={set('note')} />
      </label>
    </Dialog>
  )
}

function RemoveDialog({ agentId, rate, what, onClose }: { agentId: string; rate: AgentRate | null; what: string; onClose: () => void }) {
  const { t } = useTranslation()
  const remove = useRemoveRate(agentId)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const close = () => {
    setProblem(null)
    onClose()
  }
  return (
    <Dialog
      open={rate !== null}
      title={t('agents.rates.removeTitle', { what })}
      submitLabel={t('common.delete')}
      submitting={remove.isPending}
      problem={problem}
      danger
      onSubmit={() => rate && remove.mutate(rate.id, { onSuccess: close, onError: () => setProblem({ text: t('common.saveError') }) })}
      onClose={close}
    >
      <p className="muted">{t('agents.rates.removeHint')}</p>
    </Dialog>
  )
}
