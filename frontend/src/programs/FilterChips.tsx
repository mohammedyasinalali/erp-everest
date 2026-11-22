import { useTranslation } from 'react-i18next'
import { fee } from './text'
import type { ProgramFilter, ProgramFilterOptions } from './types'

/** The filters in use as chips under the toolbar; × removes one. */
export default function FilterChips({
  filter,
  options,
  onChange,
}: {
  filter: ProgramFilter
  options: ProgramFilterOptions | undefined
  onChange: (next: ProgramFilter) => void
}) {
  const { t } = useTranslation()
  const chips: { key: string; label: string; remove: () => ProgramFilter }[] = []
  const without = <K extends 'degree' | 'language' | 'university' | 'major' | 'country' | 'city' | 'status'>(key: K, v: string) =>
    ({ ...filter, [key]: (filter[key] as string[]).filter((x) => x !== v) }) as ProgramFilter

  filter.degree.forEach((v) => chips.push({ key: `d-${v}`, label: t(`programs.degrees.${v}`), remove: () => without('degree', v) }))
  filter.language.forEach((v) => chips.push({ key: `l-${v}`, label: t(`programs.languages.${v}`), remove: () => without('language', v) }))
  filter.university.forEach((v) =>
    chips.push({ key: `u-${v}`, label: options?.universities.find((u) => u.id === v)?.name ?? v, remove: () => without('university', v) }),
  )
  for (const key of ['major', 'country', 'city'] as const) {
    filter[key].forEach((v) => chips.push({ key: `${key}-${v}`, label: v, remove: () => without(key, v) }))
  }
  filter.status.forEach((v) => chips.push({ key: `s-${v}`, label: t(`programs.status.${v}`), remove: () => without('status', v) }))
  if (filter.priceFrom || filter.priceTo) {
    const from = filter.priceFrom ? fee(Number(filter.priceFrom), filter.currency) : '…'
    const to = filter.priceTo ? fee(Number(filter.priceTo), filter.currency) : '…'
    chips.push({ key: 'price', label: `${from} – ${to}`, remove: () => ({ ...filter, priceFrom: '', priceTo: '' }) })
  }
  const tri = { yes: t('programs.yes'), no: t('programs.no') }
  if (filter.thesis !== 'any')
    chips.push({
      key: 'thesis',
      label: filter.thesis === 'yes' ? t('programs.filter.withThesis') : t('programs.filter.withoutThesis'),
      remove: () => ({ ...filter, thesis: 'any' }),
    })
  if (filter.distance !== 'any')
    chips.push({ key: 'distance', label: `${t('programs.distance')}: ${tri[filter.distance]}`, remove: () => ({ ...filter, distance: 'any' }) })
  if (filter.evening !== 'any')
    chips.push({ key: 'evening', label: `${t('programs.evening')}: ${tri[filter.evening]}`, remove: () => ({ ...filter, evening: 'any' }) })

  if (chips.length === 0) return null
  return (
    <ul className="chips filter-chips" aria-label={t('programs.filter.active')}>
      {chips.map((c) => (
        <li key={c.key}>
          {c.label}
          <button type="button" aria-label={t('programs.remove', { name: c.label })} onClick={() => onChange(c.remove())}>
            ×
          </button>
        </li>
      ))}
    </ul>
  )
}
