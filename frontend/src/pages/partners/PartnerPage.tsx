import { useRef, useState } from 'react'
import { Link, useParams } from 'react-router'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import Form, { FormAlert, type FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import {
  useActivate,
  useCalculation,
  useDeleteDraft,
  useEndAgreement,
  useNewDraft,
  usePartner,
  useSaveTerms,
} from '../../partners/api'
import { rateText, ruleDraft, ruleText, toRule, type RuleDraft } from '../../partners/rules'
import {
  collectionTypes,
  commissionBases,
  effectiveBases,
  eligibilityConditions,
  rateKinds,
  type AgreementView,
  type PartnerDetail,
  type RateKind,
  type SaveTerms,
} from '../../partners/types'
import { useUniversities } from '../../students/api'
import NotFoundPage from '../NotFoundPage'
import RulesEditor from './RulesEditor'

const currencies: Currency[] = ['USD', 'EUR', 'TRY']
const statusPill = { Draft: 'warn', Active: 'ok', Ended: 'muted' } as const

function agreementProblem(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError) {
    if (err.code === 'draft_exists') return { text: t('partners.errors.draftExists') }
    if (err.code === 'not_draft') return { text: t('partners.errors.notDraft') }
    if (err.code === 'stale') return { text: t('partners.errors.stale') }
  }
  return refused(err, t, {
    agreement: t('partners.errors.stale'),
    effectiveFrom: t('partners.errors.startsAfterEarlier'),
    endsOn: t('partners.errors.endBeforeStart'),
    lastDay: t('partners.errors.endBeforeStart'),
    rate: t('partners.errors.rate'),
    universityIds: t('partners.errors.universities'),
  })
}

export default function PartnerPage() {
  const { id = '' } = useParams()
  const partner = usePartner(id)
  if (partner.error instanceof ApiError && partner.error.status === 404) return <NotFoundPage />
  return <QueryState query={partner}>{(p) => <Detail partner={p} />}</QueryState>
}

function Detail({ partner: p }: { partner: PartnerDetail }) {
  const { t } = useTranslation()
  const [newVersion, setNewVersion] = useState(false)
  const draft = p.versions.find((v) => v.status === 'Draft')

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/partners">{t('partners.title')}</Link>
        <span aria-hidden="true">›</span>
        <span dir="auto">{p.name}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1 dir="auto">{p.name}</h1>
          <p>
            {t(`partners.kinds.${p.kind}`)}
            {p.country && ` · ${p.country}`}
            {p.contact && ` · ${p.contact}`}
          </p>
        </div>
        <div className="actions">
          {!draft && (
            <button type="button" className="btn primary" onClick={() => setNewVersion(true)}>
              {p.versions.length === 0 ? t('partners.firstVersion') : t('partners.newVersion')}
            </button>
          )}
        </div>
      </div>

      {p.versions.length === 0 && <p className="empty card">{t('partners.noVersions')}</p>}
      {p.versions.map((v) =>
        v.status === 'Draft' ? <DraftCard key={v.id} partner={p} version={v} /> : <VersionCard key={v.id} partner={p} version={v} />,
      )}

      <NewVersionDialog partner={p} open={newVersion} onClose={() => setNewVersion(false)} />
    </>
  )
}

function VersionHeading({ version: v }: { version: AgreementView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <h2 style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
      {t('partners.version', { version: v.version })}
      <span className={`pill ${statusPill[v.status]}`}>{t(`partners.status.${v.status}`)}</span>
      <small className="muted">
        {formatDate(v.effectiveFrom, lang, { withYear: true })}
        {' – '}
        {v.endsOn ? formatDate(v.endsOn, lang, { withYear: true }) : t('partners.open')}
      </small>
    </h2>
  )
}

/** A version that was or is in force: read-only, with how it works out and what can still be done with it. */
function VersionCard({ partner: p, version: v }: { partner: PartnerDetail; version: AgreementView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [ending, setEnding] = useState(false)

  return (
    <section className="card" aria-label={t('partners.version', { version: v.version })}>
      <VersionHeading version={v} />
      <dl className="app-facts">
        <div>
          <dt>{t('partners.terms.commission')}</dt>
          <dd>
            {v.rules.length === 0 && <b dir="ltr">{rateText(v, lang)}</b>} {t(`partners.bases.${v.base}`)}
            {v.rules.map((r, i) => (
              <div key={i}>
                {i + 1}. {ruleText(r, t, lang, v.universities)}: <b dir="ltr">{rateText({ ...r, currency: v.currency }, lang)}</b>
              </div>
            ))}
          </dd>
        </div>
        {v.exclusive && (
          <div>
            <dt>{t('partners.exclusive.title')}</dt>
            <dd>{t('partners.exclusive.yes')}</dd>
          </div>
        )}
        {v.discounts.length > 0 && (
          <div>
            <dt>{t('partners.terms.discounts')}</dt>
            <dd>
              {v.discounts.map((d, i) => (
                <div key={i}>
                  {i + 1}. {d.label} <span dir="ltr">({rateText({ ...d, rate: d.value, rateKind: d.kind, currency: v.currency }, lang)})</span>
                </div>
              ))}
            </dd>
          </div>
        )}
        <div>
          <dt>{t('partners.terms.conditions')}</dt>
          <dd>{v.conditions.length ? v.conditions.map((c) => t(`partners.conditions.${c}`)).join(' · ') : '—'}</dd>
        </div>
        <div>
          <dt>{t('partners.terms.basis')}</dt>
          <dd>{t(`partners.bases2.${v.effectiveBasis}`)}</dd>
        </div>
        <div>
          <dt>{t('partners.terms.collection')}</dt>
          <dd>{t(`partners.collections.${v.collection}`)}</dd>
        </div>
        {p.kind === 'Company' && (
          <div>
            <dt>{t('partners.terms.universities')}</dt>
            <dd>{v.universities.map((u) => u.name).join(' · ') || '—'}</dd>
          </div>
        )}
        {v.exceptions && (
          <div>
            <dt>{t('partners.terms.exceptions')}</dt>
            <dd>{v.exceptions}</dd>
          </div>
        )}
        {v.activatedBy && (
          <div>
            <dt>{t('partners.activatedBy')}</dt>
            <dd>
              {v.activatedBy} · {formatDate(v.activatedAt!, lang, { withYear: true })}
            </dd>
          </div>
        )}
        <div>
          <dt>{t('partners.applications')}</dt>
          <dd>{v.applications}</dd>
        </div>
      </dl>
      <Example version={v} />
      {v.status === 'Active' && (
        <div className="actions" style={{ justifyContent: 'flex-start' }}>
          <button type="button" className="btn" onClick={() => setEnding(true)}>
            {t('partners.end')}
          </button>
        </div>
      )}
      <EndDialog version={v} open={ending} onClose={() => setEnding(false)} />
    </section>
  )
}

/** Type a fee, see what this version gives: the server works it out, so it's the same sum the system uses. */
function Example({ version: v }: { version: AgreementView }) {
  const { t, i18n } = useTranslation()
  const [fee, setFee] = useState('')
  const [rule, setRule] = useState(0)
  const amount = parseAmount(fee)
  const result = useCalculation(v.id, amount, rule)
  return (
    <div className="field-row" style={{ alignItems: 'end' }}>
      {v.rules.length > 1 && (
        <label className="field" style={{ margin: 0 }}>
          <span>{t('partners.rules.exampleOf')}</span>
          <select value={rule} onChange={(e) => setRule(Number(e.target.value))}>
            {v.rules.map((r, i) => (
              <option key={i} value={i}>
                {i + 1}. {ruleText(r, t, i18n.language, v.universities)}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="field" style={{ margin: 0 }}>
        <span>{t('partners.example', { currency: v.currency })}</span>
        <input dir="ltr" inputMode="decimal" value={fee} onChange={(e) => setFee(e.target.value)} placeholder="10000" />
      </label>
      {result.data && (
        <p role="status" style={{ margin: 0 }}>
          {result.data.commission
            ? t('partners.exampleResult', { amount: formatMoney(result.data.commission, i18n.language) })
            : t('partners.exampleNone')}
        </p>
      )}
    </div>
  )
}

function toTerms(v: AgreementView): SaveTerms {
  return {
    effectiveFrom: v.effectiveFrom,
    effectiveBasis: v.effectiveBasis,
    endsOn: v.endsOn,
    currency: v.currency,
    base: v.base,
    rateKind: v.rateKind,
    rate: v.rate,
    rules: v.rules,
    exclusive: v.exclusive,
    discounts: v.discounts,
    conditions: v.conditions,
    collection: v.collection,
    universityIds: v.universities.map((u) => u.id),
    exceptions: v.exceptions,
    notes: v.notes,
  }
}

/** A discount as typed. */
interface DiscountDraft {
  label: string
  kind: RateKind
  value: string
}

/** The draft: every term can be changed until it's put in force. */
function DraftCard({ partner: p, version: v }: { partner: PartnerDetail; version: AgreementView }) {
  const { t } = useTranslation()
  const save = useSaveTerms()
  const activate = useActivate()
  const remove = useDeleteDraft()
  const universities = useUniversities()
  const [terms, setTerms] = useState<SaveTerms>(() => toTerms(v))
  const [rate, setRate] = useState(String(v.rate || ''))
  const [rules, setRules] = useState<RuleDraft[]>(() => v.rules.map(ruleDraft))
  const byRules = rules.length > 0
  const [discounts, setDiscounts] = useState<DiscountDraft[]>(() => v.discounts.map((d) => ({ ...d, value: String(d.value) })))
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [saved, setSaved] = useState(false)
  /** The button that sent the form: only putting it in force needs the terms complete. */
  const activating = useRef(false)
  const set = (patch: Partial<SaveTerms>) => setTerms((x) => ({ ...x, ...patch }))
  // The last day an earlier version covers: a new one starts after it.
  const covered = p.versions
    .filter((x) => x.id !== v.id)
    .map((x) => (x.endsOn && x.endsOn > x.effectiveFrom ? x.endsOn : x.effectiveFrom))
    .reduce((a, b) => (a > b ? a : b), '')

  const rateProblem = (value: string, kind: RateKind) => {
    const n = parseAmount(value)
    if (n === null) return t('form.amount')
    return kind === 'Percent' && n > 100 && t('form.tooHigh', { limit: 100 })
  }

  function check() {
    return {
      ...(byRules
        ? Object.fromEntries(rules.map((r, i) => [`rules[${i}].rate`, rateProblem(r.rate, r.rateKind)]))
        : { rate: rateProblem(rate, terms.rateKind) }),
      // A row left wholly empty isn't a discount.
      ...Object.fromEntries(
        discounts.flatMap((d, i) =>
          d.label.trim() || d.value.trim()
            ? [
                [`discounts[${i}].label`, !d.label.trim() && t('form.required')],
                [`discounts[${i}].value`, rateProblem(d.value, d.kind)],
              ]
            : [],
        ),
      ),
      ...(activating.current && {
        effectiveFrom: !!covered && terms.effectiveFrom <= covered && t('partners.errors.startsAfterEarlier'),
        universityIds: p.kind === 'Company' && terms.universityIds.length === 0 && t('partners.errors.universities'),
      }),
    }
  }

  function submit() {
    const body = {
      ...terms,
      rate: byRules ? 0 : (parseAmount(rate) ?? 0),
      rules: rules.map(toRule),
      discounts: discounts.filter((d) => d.label.trim()).map((d) => ({ ...d, value: parseAmount(d.value) ?? 0 })),
    }
    const onError = (e: unknown) => setProblem(agreementProblem(e, t))
    setSaved(false)
    // Save what's on screen, then put it in force.
    save.mutate(
      { id: v.id, terms: body },
      { onSuccess: () => (activating.current ? activate.mutate(v.id, { onError }) : setSaved(true)), onError },
    )
  }

  function setDiscount(i: number, patch: Partial<DiscountDraft>) {
    setDiscounts((list) => list.map((d, j) => (j === i ? { ...d, ...patch } : d)))
  }

  return (
    <section className="card" aria-label={t('partners.version', { version: v.version })}>
      <VersionHeading version={v} />
      <p className="muted">{t('partners.draftHint')}</p>
      <Form onSubmit={submit} check={check} problem={problem} ownAlert>
        <div className="field-row">
          <label className="field">
            <span>{t('partners.terms.from')}</span>
            <input name="effectiveFrom" type="date" required value={terms.effectiveFrom} onChange={(e) => set({ effectiveFrom: e.target.value })} />
          </label>
          <label className="field">
            <span>{t('partners.terms.endsOn')}</span>
            <input name="endsOn" type="date" min={terms.effectiveFrom} value={terms.endsOn ?? ''} onChange={(e) => set({ endsOn: e.target.value || null })} />
          </label>
          <label className="field">
            <span>{t('partners.terms.basis')}</span>
            <select name="effectiveBasis" value={terms.effectiveBasis} onChange={(e) => set({ effectiveBasis: e.target.value as SaveTerms['effectiveBasis'] })}>
              {effectiveBases.map((b) => (
                <option key={b} value={b}>
                  {t(`partners.bases2.${b}`)}
                </option>
              ))}
            </select>
          </label>
        </div>

        <fieldset className="field">
          <legend>{t('partners.terms.commission')}</legend>
          <div className="checks">
            <label>
              <input type="radio" name="byRules" checked={!byRules} onChange={() => setRules([])} />
              {t('partners.rules.same')}
            </label>
            <label>
              <input type="radio" name="byRules" checked={byRules} onChange={() => setRules([ruleDraft()])} />
              {t('partners.rules.byStudent')}
            </label>
          </div>
        </fieldset>
        {byRules && (
          <div className="field">
            <RulesEditor
              rules={rules}
              onChange={setRules}
              universityIds={p.kind === 'Company' ? terms.universityIds : p.university ? [p.university.id] : []}
              universities={p.kind === 'Company' ? (universities.data ?? []).filter((u) => terms.universityIds.includes(u.id)) : []}
            />
          </div>
        )}
        <div className="field-row">
          {!byRules && (
            <>
              <label className="field">
                <span>{t('partners.terms.rateKind')}</span>
                <select name="rateKind" value={terms.rateKind} onChange={(e) => set({ rateKind: e.target.value as SaveTerms['rateKind'] })}>
                  {rateKinds.map((k) => (
                    <option key={k} value={k}>
                      {t(`partners.rateKinds.${k}`)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span>{terms.rateKind === 'Percent' ? t('partners.terms.percent') : t('partners.terms.amount')}</span>
                <input name="rate" required dir="ltr" inputMode="decimal" value={rate} onChange={(e) => setRate(e.target.value)} />
              </label>
            </>
          )}
          <label className="field">
            <span>{t('partners.terms.currency')}</span>
            <select name="currency" value={terms.currency} onChange={(e) => set({ currency: e.target.value as Currency })}>
              {currencies.map((c) => (
                <option key={c}>{c}</option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('partners.terms.base')}</span>
            <select name="base" value={terms.base} onChange={(e) => set({ base: e.target.value as SaveTerms['base'] })}>
              {commissionBases.map((b) => (
                <option key={b} value={b}>
                  {t(`partners.bases.${b}`)}
                </option>
              ))}
            </select>
          </label>
        </div>

        <fieldset className="field">
          <legend>{t('partners.terms.discounts')}</legend>
          <p className="muted" style={{ marginTop: 0 }}>
            {t('partners.discountsHint')}
          </p>
          {discounts.map((d, i) => (
            <div key={i} className="field-row" style={{ alignItems: 'end' }}>
              <label className="field">
                <span>{t('partners.discountLabel', { n: i + 1 })}</span>
                <input name={`discounts[${i}].label`} value={d.label} maxLength={100} onChange={(e) => setDiscount(i, { label: e.target.value })} />
              </label>
              <label className="field">
                <span>{t('partners.terms.rateKind')}</span>
                <select name={`discounts[${i}].kind`} value={d.kind} onChange={(e) => setDiscount(i, { kind: e.target.value as RateKind })}>
                  {rateKinds.map((k) => (
                    <option key={k} value={k}>
                      {t(`partners.rateKinds.${k}`)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span>{t('partners.discountValue')}</span>
                <input
                  name={`discounts[${i}].value`}
                  dir="ltr"
                  inputMode="decimal"
                  value={d.value}
                  onChange={(e) => setDiscount(i, { value: e.target.value })}
                />
              </label>
              <button
                type="button"
                className="link-btn"
                onClick={() => setDiscounts((list) => list.filter((_, j) => j !== i))}
              >
                {t('common.delete')}
              </button>
            </div>
          ))}
          <button
            type="button"
            className="link-btn"
            onClick={() => setDiscounts((list) => [...list, { label: '', kind: 'Percent', value: '' }])}
          >
            {t('partners.addDiscount')}
          </button>
        </fieldset>

        <fieldset className="field">
          <legend>{t('partners.terms.conditions')}</legend>
          <div className="checks">
            {eligibilityConditions.map((c) => (
              <label key={c}>
                <input
                  type="checkbox"
                  name="conditions"
                  checked={terms.conditions.includes(c)}
                  onChange={(e) =>
                    set({ conditions: e.target.checked ? [...terms.conditions, c] : terms.conditions.filter((x) => x !== c) })
                  }
                />{' '}
                {t(`partners.conditions.${c}`)}
              </label>
            ))}
          </div>
        </fieldset>

        {p.kind === 'Company' && (
          <fieldset className="field">
            <legend>{t('partners.terms.universities')}</legend>
            <div className="checks">
              {(universities.data ?? []).map((u) => (
                <label key={u.id}>
                  <input
                    type="checkbox"
                    name="universityIds"
                    checked={terms.universityIds.includes(u.id)}
                    onChange={(e) => {
                      set({
                        universityIds: e.target.checked ? [...terms.universityIds, u.id] : terms.universityIds.filter((x) => x !== u.id),
                      })
                      // A rule is only about universities the version covers.
                      if (!e.target.checked) setRules(rules.map((r) => ({ ...r, universities: r.universities.filter((x) => x !== u.id) })))
                    }}
                  />{' '}
                  {u.name}
                </label>
              ))}
            </div>
          </fieldset>
        )}

        <fieldset className="field">
          <legend>{t('partners.exclusive.title')}</legend>
          <div className="checks">
            <label>
              <input type="checkbox" name="exclusive" checked={terms.exclusive} onChange={(e) => set({ exclusive: e.target.checked })} />{' '}
              {t('partners.exclusive.label')}
            </label>
          </div>
        </fieldset>

        <div className="field-row">
          <label className="field">
            <span>{t('partners.terms.collection')}</span>
            <select name="collection" value={terms.collection} onChange={(e) => set({ collection: e.target.value as SaveTerms['collection'] })}>
              {collectionTypes.map((c) => (
                <option key={c} value={c}>
                  {t(`partners.collections.${c}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('partners.terms.exceptions')}</span>
            <input name="exceptions" maxLength={2000} value={terms.exceptions ?? ''} onChange={(e) => set({ exceptions: e.target.value || null })} />
          </label>
        </div>
        <label className="field">
          <span>{t('partners.terms.notes')}</span>
          <textarea name="notes" maxLength={2000} rows={2} value={terms.notes ?? ''} onChange={(e) => set({ notes: e.target.value || null })} />
        </label>

        <FormAlert
          otherwise={
            saved && (
              <p className="notice" role="status">
                {t('partners.saved')}
              </p>
            )
          }
        />
        <div className="actions" style={{ justifyContent: 'flex-start' }}>
          <button type="submit" className="btn" disabled={save.isPending} onClick={() => (activating.current = false)}>
            {t('partners.saveDraft')}
          </button>
          <button
            type="submit"
            className="btn primary"
            disabled={save.isPending || activate.isPending}
            onClick={() => (activating.current = true)}
          >
            {t('partners.activate')}
          </button>
          <button
            type="button"
            className="btn danger"
            disabled={remove.isPending}
            onClick={() => remove.mutate(v.id, { onError: (e) => setProblem(agreementProblem(e, t)) })}
          >
            {t('partners.deleteDraft')}
          </button>
        </div>
      </Form>
    </section>
  )
}

function NewVersionDialog({ partner: p, open, onClose }: { partner: PartnerDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const create = useNewDraft(p.id)
  const latest = p.versions[0]
  const [from, setFrom] = useState(todayIso())
  const [currency, setCurrency] = useState<Currency>(latest?.currency ?? 'USD')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  return (
    <Dialog
      open={open}
      title={latest ? t('partners.newVersion') : t('partners.firstVersion')}
      subtitle={latest ? t('partners.newVersionHint', { version: latest.version }) : undefined}
      submitLabel={t('common.save')}
      submitting={create.isPending}
      problem={problem}
      onSubmit={() =>
        create.mutate({ currency, effectiveFrom: from }, { onSuccess: onClose, onError: (e) => setProblem(agreementProblem(e, t)) })
      }
      onClose={() => {
        setProblem(null)
        onClose()
      }}
    >
      <label className="field">
        <span>{t('partners.terms.from')}</span>
        <input name="effectiveFrom" type="date" required value={from} onChange={(e) => setFrom(e.target.value)} />
      </label>
      {!latest && (
        <label className="field">
          <span>{t('partners.terms.currency')}</span>
          <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
      )}
    </Dialog>
  )
}

function EndDialog({ version: v, open, onClose }: { version: AgreementView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const end = useEndAgreement()
  const [lastDay, setLastDay] = useState(todayIso())
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open={open}
      title={t('partners.end')}
      subtitle={t('partners.endHint')}
      submitLabel={t('partners.end')}
      danger
      submitting={end.isPending}
      problem={problem}
      onSubmit={() => end.mutate({ id: v.id, lastDay }, { onSuccess: onClose, onError: (e) => setProblem(agreementProblem(e, t)) })}
      onClose={() => {
        setProblem(null)
        onClose()
      }}
    >
      <label className="field">
        <span>{t('partners.lastDay')}</span>
        <input name="lastDay" type="date" required value={lastDay} onChange={(e) => setLastDay(e.target.value)} />
      </label>
    </Dialog>
  )
}
