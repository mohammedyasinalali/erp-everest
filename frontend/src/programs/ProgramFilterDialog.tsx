import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import { currencies, type Currency } from '../lib/format'
import MultiPick from './MultiPick'
import { emptyFilter, programStatuses, type ProgramFilter, type ProgramFilterOptions, type Tri } from './types'

function TriPick({ label, labels, value, onChange }: { label: string; labels: [string, string, string]; value: Tri; onChange: (v: Tri) => void }) {
  const values: Tri[] = ['yes', 'no', 'any']
  return (
    <div className="field">
      <span>{label}</span>
      <div className="filters" role="group" aria-label={label}>
        {values.map((v, i) => (
          <button key={v} type="button" aria-pressed={value === v} onClick={() => onChange(v)}>
            {labels[i]}
          </button>
        ))}
      </div>
    </div>
  )
}

/** All the catalog filters in one dialog, after the reference screen. */
export default function ProgramFilterDialog({
  open,
  value,
  options,
  onApply,
  onClose,
}: {
  open: boolean
  value: ProgramFilter
  options: ProgramFilterOptions | undefined
  onApply: (filter: ProgramFilter) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const [draft, setDraft] = useState(value)
  const [wasOpen, setWasOpen] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setDraft(value)
      setError(null)
    }
  }

  const set = <K extends keyof ProgramFilter>(key: K) => (next: ProgramFilter[K]) => setDraft((d) => ({ ...d, [key]: next }))
  const list = (values: string[] | undefined) => (values ?? []).map((v) => ({ value: v, label: v }))

  function apply() {
    const from = draft.priceFrom.trim() ? Number(draft.priceFrom) : null
    const to = draft.priceTo.trim() ? Number(draft.priceTo) : null
    if ((from !== null && !(from >= 0)) || (to !== null && !(to >= 0)) || (from !== null && to !== null && from > to)) {
      return setError(t('programs.filter.priceInvalid'))
    }
    onApply(draft)
  }

  return (
    <Dialog open={open} title={t('programs.filter.title')} submitLabel={t('programs.filter.apply')} onSubmit={apply} onClose={onClose}>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="field-row">
        <MultiPick
          label={t('programs.filter.degree')}
          options={(options?.degrees ?? []).map((d) => ({ value: d, label: t(`programs.degrees.${d}`) }))}
          value={draft.degree}
          onChange={set('degree')}
        />
        <MultiPick
          label={t('programs.filter.language')}
          options={(options?.languages ?? []).map((l) => ({ value: l, label: t(`programs.languages.${l}`) }))}
          value={draft.language}
          onChange={set('language')}
        />
      </div>
      <MultiPick
        label={t('programs.filter.university')}
        options={(options?.universities ?? []).map((u) => ({ value: u.id, label: u.name }))}
        value={draft.university}
        onChange={set('university')}
      />
      <MultiPick label={t('programs.filter.major')} options={list(options?.majors)} value={draft.major} onChange={set('major')} />
      <div className="field-row">
        <MultiPick label={t('programs.filter.country')} options={list(options?.countries)} value={draft.country} onChange={set('country')} />
        <MultiPick label={t('programs.filter.city')} options={list(options?.cities)} value={draft.city} onChange={set('city')} />
      </div>
      <MultiPick
        label={t('programs.filter.status')}
        options={programStatuses.map((s) => ({ value: s, label: t(`programs.status.${s}`) }))}
        value={draft.status}
        onChange={set('status')}
      />
      <div className="field">
        <span id="price-range">{t('programs.filter.price')}</span>
        <div className="price-range" role="group" aria-labelledby="price-range">
          <input
            aria-label={t('programs.filter.from')}
            placeholder={t('programs.filter.from')}
            type="number"
            min={0}
            dir="ltr"
            value={draft.priceFrom}
            onChange={(e) => set('priceFrom')(e.target.value)}
          />
          <input
            aria-label={t('programs.filter.to')}
            placeholder={t('programs.filter.to')}
            type="number"
            min={0}
            dir="ltr"
            value={draft.priceTo}
            onChange={(e) => set('priceTo')(e.target.value)}
          />
          <select aria-label={t('upload.currency')} value={draft.currency} onChange={(e) => set('currency')(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </div>
      </div>
      <TriPick
        label={t('programs.filter.thesis')}
        labels={[t('programs.filter.withThesis'), t('programs.filter.withoutThesis'), t('programs.filter.both')]}
        value={draft.thesis}
        onChange={set('thesis')}
      />
      <TriPick
        label={t('programs.distance')}
        labels={[t('programs.yes'), t('programs.no'), t('programs.filter.both')]}
        value={draft.distance}
        onChange={set('distance')}
      />
      <TriPick
        label={t('programs.evening')}
        labels={[t('programs.yes'), t('programs.no'), t('programs.filter.both')]}
        value={draft.evening}
        onChange={set('evening')}
      />
      <button type="button" className="link-btn" onClick={() => setDraft({ ...emptyFilter, search: draft.search })}>
        {t('programs.filter.reset')}
      </button>
    </Dialog>
  )
}
