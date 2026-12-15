import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { currencies, type Currency } from '../../lib/format'
import { useHolders, useSaveLocation } from '../../treasury/api'
import { locationKinds, type LocationKind, type LocationRow } from '../../treasury/types'

/** Opens a location (or renames it, changes who holds it, closes it when empty): the deputy and the CEO. */
export default function LocationDialog({
  open,
  onClose,
  today,
  location,
}: {
  open: boolean
  onClose: () => void
  today: string
  location?: LocationRow
}) {
  const { t } = useTranslation()
  const holders = useHolders(open)
  const save = useSaveLocation()
  const [name, setName] = useState(location?.name ?? '')
  const [kind, setKind] = useState<LocationKind>(location?.kind ?? 'Safe')
  const [currency, setCurrency] = useState<Currency>(location?.currency ?? 'USD')
  const [holderId, setHolderId] = useState(location?.holderId ?? '')
  const [opening, setOpening] = useState('0')
  const [openedOn, setOpenedOn] = useState(today)
  const [legacyRef, setLegacyRef] = useState('')
  const [close, setClose] = useState(false)
  const [error, setError] = useState<string | null>(null)

  function submit() {
    const balance = Number(opening)
    if (!name.trim() || !holderId || !(balance >= 0)) {
      setError(t('treasury.location.incomplete'))
      return
    }
    setError(null)
    const body = location
      ? { name: name.trim(), holderId, close }
      : { name: name.trim(), kind, currency, holderId, openingBalance: balance, openedOn, legacyRef: legacyRef.trim() || null }
    save.mutate(
      { id: location?.id, body },
      {
        onSuccess: onClose,
        onError: (e) => {
          const field = e instanceof ApiError ? Object.keys(e.errors)[0] : undefined
          setError(
            field === 'name' ? t('treasury.location.nameTaken')
              : field === 'legacyRef' ? t('treasury.location.legacyTaken')
                : e instanceof ApiError && e.code === 'not_empty' ? t('treasury.location.notEmpty')
                  : e instanceof ApiError && e.code === 'period_closed' ? t('treasury.errors.period_closed')
                    : t('common.saveError'),
          )
        },
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={location ? location.name : t('treasury.location.add')}
      subtitle={location ? undefined : t('treasury.location.addNote')}
      submitLabel={t('treasury.location.save')}
      submitting={save.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('treasury.location.name')}</span>
        <input value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
      </label>
      {!location && (
        <div className="toolbar">
          <label className="field">
            <span>{t('treasury.location.kind')}</span>
            <select value={kind} onChange={(e) => setKind(e.target.value as LocationKind)}>
              {locationKinds.map((k) => (
                <option key={k} value={k}>
                  {t(`treasury.locationKinds.${k}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('treasury.location.currency')}</span>
            <select value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
              {currencies.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </label>
        </div>
      )}
      <label className="field">
        <span>{t('treasury.location.holder')}</span>
        <select value={holderId} onChange={(e) => setHolderId(e.target.value)}>
          <option value="">—</option>
          {(holders.data ?? []).map((h) => (
            <option key={h.id} value={h.id}>
              {h.name}
            </option>
          ))}
        </select>
      </label>
      {!location && (
        <>
          <div className="toolbar">
            <label className="field">
              <span>{t('treasury.location.opening')}</span>
              <input inputMode="decimal" dir="ltr" value={opening} onChange={(e) => setOpening(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('treasury.location.openedOn')}</span>
              <input type="date" value={openedOn} max={today} onChange={(e) => setOpenedOn(e.target.value)} />
            </label>
          </div>
          <label className="field">
            <span>{t('treasury.location.legacyRef')}</span>
            <input value={legacyRef} maxLength={80} dir="ltr" onChange={(e) => setLegacyRef(e.target.value)} />
            <small className="muted">{t('treasury.location.legacyNote')}</small>
          </label>
        </>
      )}
      {location && !location.closedOn && (
        <div className="checks">
          <label>
            <input type="checkbox" checked={close} onChange={(e) => setClose(e.target.checked)} />
            {t('treasury.location.close')}
          </label>
        </div>
      )}
    </Dialog>
  )
}
