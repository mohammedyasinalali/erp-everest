import { useId } from 'react'
import { useTranslation } from 'react-i18next'

/** Pick several values: a dropdown to add one, chips (×) to remove. Like the reference filter. */
export default function MultiPick<T extends string>({
  label,
  options,
  value,
  onChange,
}: {
  label: string
  options: { value: T; label: string }[]
  value: T[]
  onChange: (next: T[]) => void
}) {
  const { t } = useTranslation()
  const id = useId()
  const left = options.filter((o) => !value.includes(o.value))
  const name = (v: T) => options.find((o) => o.value === v)?.label ?? v

  return (
    <div className="field">
      <label htmlFor={id}>
        <span>{label}</span>
      </label>
      {value.length > 0 && (
        <ul className="chips" aria-label={label}>
          {value.map((v) => (
            <li key={v}>
              {name(v)}
              <button type="button" aria-label={t('programs.remove', { name: name(v) })} onClick={() => onChange(value.filter((x) => x !== v))}>
                ×
              </button>
            </li>
          ))}
        </ul>
      )}
      <select id={id} value="" onChange={(e) => e.target.value && onChange([...value, e.target.value as T])} disabled={left.length === 0}>
        <option value="">{t('programs.choose')}</option>
        {left.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
    </div>
  )
}
