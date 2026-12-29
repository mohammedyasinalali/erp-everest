import { useTranslation } from 'react-i18next'
import styles from './PickMany.module.css'

export interface PickOption {
  value: string
  label: string
}

/** Several of a list, picked one by one from a select; each picked one shows below and goes with a click. */
export default function PickMany({
  label,
  name,
  any,
  options,
  value,
  onChange,
}: {
  label: string
  name: string
  /** What an empty list means, shown in the select: "All". */
  any: string
  options: PickOption[]
  value: string[]
  onChange: (value: string[]) => void
}) {
  const { t } = useTranslation()
  const labelOf = (v: string) => options.find((o) => o.value === v)?.label ?? v
  return (
    <div className="field">
      <label>
        <span>{label}</span>
        <select name={name} value="" onChange={(e) => onChange([...value, e.target.value])}>
          <option value="">{value.length === 0 ? any : t('common.addAnother')}</option>
          {options
            .filter((o) => !value.includes(o.value))
            .map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
        </select>
      </label>
      {value.length > 0 && (
        <div className={styles.picked}>
          {value.map((v) => (
            <button
              key={v}
              type="button"
              className={`pill info ${styles.chip}`}
              aria-label={t('common.remove', { name: labelOf(v) })}
              onClick={() => onChange(value.filter((x) => x !== v))}
            >
              <span dir="auto">{labelOf(v)}</span>
              <span aria-hidden="true">×</span>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
