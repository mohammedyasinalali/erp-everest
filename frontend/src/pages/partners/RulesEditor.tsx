import { useTranslation } from 'react-i18next'
import { countryCodes } from '../../applications/countries'
import { countryName } from '../../applications/text'
import { intakeTerms, type IntakeTerm } from '../../applications/types'
import PickMany from '../../components/PickMany'
import { useFaculties } from '../../partners/api'
import { ruleDraft, type RuleDraft } from '../../partners/rules'
import { rateKinds, type RateKind } from '../../partners/types'
import { degrees, studyLanguages, type Degree, type StudyLanguage } from '../../programs/types'

/**
 * The commission by nationality, degree, faculty, language and semester, and for a company by university (R04-02):
 * tried in order, the first that fits.
 */
export default function RulesEditor({
  rules,
  onChange,
  universityIds,
  universities = [],
}: {
  rules: RuleDraft[]
  onChange: (rules: RuleDraft[]) => void
  /** The universities the agreement covers: their faculties can be picked. */
  universityIds: string[]
  /** For a company: the universities the version covers, which a rule can be about. */
  universities?: { id: string; name: string }[]
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const faculties = useFaculties(universityIds)
  const set = (i: number, patch: Partial<RuleDraft>) => onChange(rules.map((r, j) => (j === i ? { ...r, ...patch } : r)))
  const up = (i: number) => onChange(rules.map((r, j) => (j === i - 1 ? rules[i] : j === i ? rules[i - 1] : r)))
  const countries = countryCodes
    .map((value) => ({ value, label: countryName(value, lang) }))
    .sort((a, b) => a.label.localeCompare(b.label, lang))
  const all = t('partners.rules.all')

  return (
    <>
      <p className="muted" style={{ marginTop: 0 }}>
        {t('partners.rules.hint')}
      </p>
      {rules.map((r, i) => (
        <fieldset key={r.key} className="field rule" aria-label={t('partners.rules.rule', { n: i + 1 })}>
          <legend>{t('partners.rules.rule', { n: i + 1 })}</legend>
          <div className="field-row">
            <label className="field">
              <span>{t('partners.terms.rateKind')}</span>
              <select name={`rules[${i}].rateKind`} value={r.rateKind} onChange={(e) => set(i, { rateKind: e.target.value as RateKind })}>
                {rateKinds.map((k) => (
                  <option key={k} value={k}>
                    {t(`partners.rateKinds.${k}`)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{r.rateKind === 'Percent' ? t('partners.terms.percent') : t('partners.terms.amount')}</span>
              <input
                name={`rules[${i}].rate`}
                required
                dir="ltr"
                inputMode="decimal"
                value={r.rate}
                onChange={(e) => set(i, { rate: e.target.value })}
              />
            </label>
            {/* With one university there is nothing to tell apart. */}
            {universities.length > 1 && (
              <PickMany
                label={t('partners.rules.university')}
                name={`rules[${i}].universities`}
                any={all}
                options={universities.map((u) => ({ value: u.id, label: u.name }))}
                value={r.universities}
                onChange={(v) => set(i, { universities: v })}
              />
            )}
            <PickMany
              label={t('partners.rules.nationality')}
              name={`rules[${i}].nationalities`}
              any={all}
              options={countries}
              value={r.nationalities}
              onChange={(nationalities) => set(i, { nationalities })}
            />
            <PickMany
              label={t('partners.rules.degree')}
              name={`rules[${i}].degrees`}
              any={all}
              options={degrees.map((d) => ({ value: d, label: t(`programs.degrees.${d}`) }))}
              value={r.degrees}
              onChange={(v) => set(i, { degrees: v as Degree[] })}
            />
            <PickMany
              label={t('partners.rules.faculty')}
              name={`rules[${i}].faculties`}
              any={all}
              options={(faculties.data ?? []).map((f) => ({ value: f, label: f }))}
              value={r.faculties}
              onChange={(v) => set(i, { faculties: v })}
            />
            <PickMany
              label={t('partners.rules.language')}
              name={`rules[${i}].languages`}
              any={all}
              options={studyLanguages.map((l) => ({ value: l, label: t(`programs.languages.${l}`) }))}
              value={r.languages}
              onChange={(v) => set(i, { languages: v as StudyLanguage[] })}
            />
            <PickMany
              label={t('partners.rules.term')}
              name={`rules[${i}].terms`}
              any={all}
              options={intakeTerms.map((x) => ({ value: x, label: t(`applications.terms.${x}`) }))}
              value={r.terms}
              onChange={(v) => set(i, { terms: v as IntakeTerm[] })}
            />
          </div>
          <div className="actions" style={{ justifyContent: 'flex-start' }}>
            {i > 0 && (
              <button type="button" className="link-btn" onClick={() => up(i)}>
                {t('partners.rules.up')}
              </button>
            )}
            {rules.length > 1 && (
              <button type="button" className="link-btn" onClick={() => onChange(rules.filter((_, j) => j !== i))}>
                {t('partners.rules.remove')}
              </button>
            )}
          </div>
        </fieldset>
      ))}
      <button type="button" className="link-btn" onClick={() => onChange([...rules, ruleDraft()])}>
        {t('partners.rules.add')}
      </button>
    </>
  )
}
