import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParties } from '../../treasury/api'
import { partyKinds, type Party, type PartyKind } from '../../treasury/types'

/** Who a debt or an advance is with: someone in the system, found by name, or anyone else by name. */
export default function PartyFields({
  value,
  onChange,
  names,
  kinds = partyKinds,
}: {
  value: Party
  onChange: (p: Party) => void
  /** The kinds offered: the ones this user may pick here. */
  kinds?: PartyKind[]
  /** What the request calls them. */
  names: { kind: string; id: string; name: string }
}) {
  const { t } = useTranslation()
  const [search, setSearch] = useState('')
  const parties = useParties(value.kind, search.trim(), true)
  return (
    <>
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.partyKind')}</span>
          <select name={names.kind} value={value.kind} onChange={(e) => onChange({ ...value, kind: e.target.value as PartyKind, id: '' })}>
            {kinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.partyKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
        {value.kind === 'Other' ? (
          <label key="name" className="field">
            <span>{t('treasury.obligations.partyName')}</span>
            <input name={names.name} required value={value.name} maxLength={200} onChange={(e) => onChange({ ...value, name: e.target.value })} />
          </label>
        ) : (
          <label key="find" className="field">
            <span>{t('treasury.obligations.find')}</span>
            <input name="partySearch" type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
          </label>
        )}
      </div>
      {value.kind !== 'Other' && (
        <label className="field">
          <span>{t('treasury.obligations.party')}</span>
          <select name={names.id} required value={value.id} onChange={(e) => onChange({ ...value, id: e.target.value })}>
            <option value="">—</option>
            {parties.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      )}
    </>
  )
}
