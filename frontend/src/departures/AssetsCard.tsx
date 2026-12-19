import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../components/Dialog'
import { ApiError } from '../lib/api'
import { formatDate, todayIso } from '../lib/format'
import { useReturnAsset, useSaveAsset } from './api'
import { assetKinds, type AssetKind, type AssetRow } from './types'

function errorText(err: unknown, t: (key: string) => string): string {
  if (err instanceof ApiError) {
    if (err.code === 'already_returned' || err.code === 'changed') return t(`assets.errors.${err.code}`)
    if (err.status === 400) return t('assets.errors.invalid')
    if (err.status === 403) return t('assets.errors.forbidden')
  }
  return t('common.saveError')
}

/**
 * What an employee holds of the company's (R09-04): devices, outside accounts, keys. What was given back stays in the
 * list, with the day and who took it.
 */
export default function AssetsCard({ employeeId, assets, canAdd }: { employeeId: string; assets: AssetRow[]; canAdd: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [editing, setEditing] = useState<AssetRow | 'new' | null>(null)
  const [returning, setReturning] = useState<AssetRow | null>(null)
  const held = assets.filter((a) => a.isHeld).length

  return (
    <section className="card" aria-label={t('assets.title')}>
      <div className="pane-head">
        <div>
          <h2 style={{ margin: 0 }}>{t('assets.title')}</h2>
          <p>{held > 0 ? t('assets.held', { count: held }) : t('assets.noneHeld')}</p>
        </div>
        {canAdd && (
          <button type="button" className="btn" onClick={() => setEditing('new')}>
            + {t('assets.add')}
          </button>
        )}
      </div>
      {assets.length === 0 ? (
        <p className="empty">{t('assets.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th>{t('assets.name')}</th>
                <th>{t('assets.kind')}</th>
                <th>{t('assets.givenOn')}</th>
                <th>{t('assets.state')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {assets.map((a) => (
                <tr key={a.id}>
                  <td>
                    <bdi>{a.name}</bdi>
                    {a.identifier && (
                      <div className="muted">
                        <bdi dir="ltr">{a.identifier}</bdi>
                      </div>
                    )}
                    {a.note && (
                      <div className="muted" dir="auto">
                        {a.note}
                      </div>
                    )}
                  </td>
                  <td>{t(`assets.kinds.${a.kind}`)}</td>
                  <td>{formatDate(a.givenOn, lang, { withYear: true })}</td>
                  <td>
                    {a.isHeld ? (
                      <span className="pill warn">{t('assets.withThem')}</span>
                    ) : (
                      <>
                        <span className="pill ok">{t('assets.returnedOn', { date: formatDate(a.returnedOn!, lang, { withYear: true }) })}</span>
                        <div className="muted" dir="auto">
                          {[a.returnedTo?.name, a.returnNote].filter(Boolean).join(' · ')}
                        </div>
                      </>
                    )}
                  </td>
                  <td>
                    {a.isHeld && (
                      <div className="actions" style={{ display: 'flex', gap: 8 }}>
                        <button type="button" className="btn sm" aria-label={t('assets.editNamed', { name: a.name })} onClick={() => setEditing(a)}>
                          {t('common.edit')}
                        </button>
                        <button
                          type="button"
                          className="btn sm primary"
                          aria-label={t('assets.returnNamed', { name: a.name })}
                          onClick={() => setReturning(a)}
                        >
                          {t('assets.return')}
                        </button>
                      </div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <AssetDialog employeeId={employeeId} target={editing} onClose={() => setEditing(null)} />
      <ReturnDialog target={returning} onClose={() => setReturning(null)} />
    </section>
  )
}

function AssetDialog({ employeeId, target, onClose }: { employeeId: string; target: AssetRow | 'new' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSaveAsset(employeeId)
  const [kind, setKind] = useState<AssetKind>('Device')
  const [name, setName] = useState('')
  const [identifier, setIdentifier] = useState('')
  const [givenOn, setGivenOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(target)

  if (target !== shown) {
    setShown(target)
    if (target) {
      const a = target === 'new' ? null : target
      setKind(a?.kind ?? 'Device')
      setName(a?.name ?? '')
      setIdentifier(a?.identifier ?? '')
      setGivenOn(a?.givenOn ?? todayIso())
      setNote(a?.note ?? '')
      setError(null)
    }
  }

  const isNew = target === 'new'

  function submit() {
    if (!target) return
    if (!name.trim()) return setError(t('assets.nameRequired'))
    const body = { kind, name: name.trim(), identifier: identifier.trim() || null, note: note.trim() || null }
    save.mutate(
      isNew ? { body: { ...body, givenOn } } : { id: (target as AssetRow).id, body },
      { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) },
    )
  }

  return (
    <Dialog
      open={target !== null}
      title={t(isNew ? 'assets.addTitle' : 'assets.editTitle')}
      subtitle={t('assets.formHint')}
      submitLabel={t('common.save')}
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
        <span>{t('assets.kind')}</span>
        <select value={kind} onChange={(e) => setKind(e.target.value as AssetKind)}>
          {assetKinds.map((k) => (
            <option key={k} value={k}>
              {t(`assets.kinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('assets.name')}</span>
        <input dir="auto" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('assets.identifier')}</span>
        <input dir="ltr" maxLength={200} value={identifier} onChange={(e) => setIdentifier(e.target.value)} />
      </label>
      {isNew && (
        <label className="field">
          <span>{t('assets.givenOn')}</span>
          <input type="date" max={todayIso()} value={givenOn} onChange={(e) => setGivenOn(e.target.value)} />
        </label>
      )}
      <label className="field">
        <span>{t('assets.note')}</span>
        <textarea dir="auto" maxLength={500} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function ReturnDialog({ target, onClose }: { target: AssetRow | null; onClose: () => void }) {
  const { t } = useTranslation()
  const giveBack = useReturnAsset()
  const [on, setOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(target)

  if (target !== shown) {
    setShown(target)
    if (target) {
      setOn(todayIso())
      setNote('')
      setError(null)
    }
  }

  return (
    <Dialog
      open={target !== null}
      title={t('assets.returnTitle', { name: target?.name ?? '' })}
      subtitle={t('assets.returnHint')}
      submitLabel={t('assets.return')}
      submitting={giveBack.isPending}
      onSubmit={() => {
        if (!target || !on) return
        giveBack.mutate(
          { id: target.id, returnedOn: on, note: note.trim() || null },
          { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) },
        )
      }}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('assets.returnDay')}</span>
        <input type="date" min={target?.givenOn} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('assets.returnNote')}</span>
        <textarea dir="auto" maxLength={500} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
