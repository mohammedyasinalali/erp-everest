import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { currencies, formatDate, formatMoney, formatMoneyList, type Currency } from '../../lib/format'
import { useAssets, useRemoveAsset, useSaveAsset } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import { assetKinds, zeroOrMore, type AssetKind, type AssetRow, type AssetsView, type SaveAsset } from '../../treasury/types'

/** What the company owns besides cash, debts and grants (R08-01), at what it's worth now. It counts in the net assets. */
export default function AssetsPage() {
  const { t, i18n } = useTranslation()
  const user = useAuth().state.user
  const query = useAssets()
  const [editing, setEditing] = useState<AssetRow | 'new' | null>(null)
  const [removing, setRemoving] = useState<AssetRow | null>(null)
  const records = can(user, 'treasury.record')
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('assets.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('assets.title')}</h1>
          <p>{t('assets.subtitle')}</p>
        </div>
        <div className="actions">
          {records && (
            <button type="button" className="btn primary" onClick={() => setEditing('new')}>
              {t('assets.add')}
            </button>
          )}
        </div>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <section className="card">
              {v.items.length === 0 ? (
                <p className="empty">{t('assets.none')}</p>
              ) : (
                <>
                  <p>
                    <strong>{t('assets.total', { money: formatMoneyList(v.totals, i18n.language) })}</strong>
                  </p>
                  <Table
                    rows={v.items}
                    onEdit={records ? setEditing : undefined}
                    onRemove={can(user, 'treasury.supervise') ? setRemoving : undefined}
                  />
                </>
              )}
            </section>
            {editing && <AssetDialog view={v} asset={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
            {removing && <RemoveDialog asset={removing} today={v.today} onClose={() => setRemoving(null)} />}
          </>
        )}
      </QueryState>
    </>
  )
}

function Table({ rows, onEdit, onRemove }: { rows: AssetRow[]; onEdit?: (a: AssetRow) => void; onRemove?: (a: AssetRow) => void }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('assets.name')}</th>
            <th>{t('assets.value')}</th>
            <th>{t('assets.cost')}</th>
            <th>{t('assets.responsible')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((a) => (
            <tr key={a.id} className={a.removedOn ? 'muted' : undefined}>
              <td>
                <strong>
                  <bdi>{a.name}</bdi>
                </strong>
                <div>
                  <small className="muted">
                    {[t(`assets.kinds.${a.kind}`), a.place, a.legacyRef && t('treasury.location.legacy', { ref: a.legacyRef }), a.note].filter(Boolean).join(' · ')}
                    {a.removedOn && ` · ${t('assets.removed', { date: formatDate(a.removedOn, lang, { withYear: true }), reason: a.removeReason ?? '' })}`}
                  </small>
                </div>
              </td>
              <td>{a.removedOn ? '—' : formatMoney({ amount: a.value, currency: a.currency }, lang)}</td>
              <td>
                {formatMoney({ amount: a.cost, currency: a.currency }, lang)}
                <div>
                  <small className="muted">{formatDate(a.purchasedOn, lang, { withYear: true })}</small>
                </div>
              </td>
              <td>{a.responsible ?? '—'}</td>
              <td>
                {!a.removedOn && (
                  <span className="inline-actions">
                    {onEdit && (
                      <button type="button" className="btn small" onClick={() => onEdit(a)}>
                        {t('assets.edit')}
                      </button>
                    )}
                    {onRemove && (
                      <button type="button" className="btn small" onClick={() => onRemove(a)}>
                        {t('assets.remove')}
                      </button>
                    )}
                  </span>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function AssetDialog({ view, asset, onClose }: { view: AssetsView; asset: AssetRow | null; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSaveAsset()
  const [kind, setKind] = useState<AssetKind>(asset?.kind ?? 'Furniture')
  const [name, setName] = useState(asset?.name ?? '')
  const [place, setPlace] = useState(asset?.place ?? '')
  const [responsibleId, setResponsibleId] = useState(asset?.responsibleId ?? '')
  const [purchasedOn, setPurchasedOn] = useState(view.today)
  const [cost, setCost] = useState('')
  const [value, setValue] = useState(asset ? String(asset.value) : '')
  const [currency, setCurrency] = useState<Currency>(asset?.currency ?? 'USD')
  const [legacyRef, setLegacyRef] = useState('')
  const [note, setNote] = useState(asset?.note ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  function submit() {
    setProblem(null)
    const body: SaveAsset = {
      kind,
      name: name.trim(),
      place: place.trim() || null,
      responsibleId: responsibleId || null,
      value: Number(value),
      note: note.trim() || null,
      ...(!asset && { purchasedOn, cost: Number(cost), currency, legacyRef: legacyRef.trim() || null }),
    }
    save.mutate(
      { id: asset?.id, body },
      {
        onSuccess: onClose,
        onError: (e) => setProblem(treasuryRefusal(e, t, { legacyRef: t('treasury.location.legacyTaken'), asset: t('assets.changed') })),
      },
    )
  }

  return (
    <Dialog
      open
      title={asset ? asset.name : t('assets.add')}
      subtitle={asset ? undefined : t('assets.addNote')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      check={() => ({
        cost: !asset && !zeroOrMore(cost) && t('treasury.zeroOrMore'),
        value: !zeroOrMore(value) && t('treasury.zeroOrMore'),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('assets.name')}</span>
        <input name="name" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('assets.kind')}</span>
          <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as AssetKind)}>
            {assetKinds.map((k) => (
              <option key={k} value={k}>
                {t(`assets.kinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('assets.place')}</span>
          <input name="place" maxLength={200} value={place} onChange={(e) => setPlace(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('assets.responsible')}</span>
        <select name="responsibleId" value={responsibleId} onChange={(e) => setResponsibleId(e.target.value)}>
          <option value="">—</option>
          {/* Whoever had it keeps their place in the list, even once their account is closed. */}
          {asset?.responsibleId && !view.people.some((p) => p.id === asset.responsibleId) && (
            <option value={asset.responsibleId}>{asset.responsible}</option>
          )}
          {view.people.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name}
            </option>
          ))}
        </select>
      </label>
      {!asset && (
        <>
          <div className="field-row">
            <label className="field">
              <span>{t('assets.cost')}</span>
              <input name="cost" required inputMode="decimal" dir="ltr" value={cost} onChange={(e) => setCost(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('treasury.location.currency')}</span>
              <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
                {currencies.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <label className="field">
            <span>{t('assets.purchasedOn')}</span>
            <input name="purchasedOn" type="date" required max={view.today} value={purchasedOn} onChange={(e) => setPurchasedOn(e.target.value)} />
          </label>
        </>
      )}
      <label className="field">
        <span>{t('assets.value')}</span>
        <input name="value" required inputMode="decimal" dir="ltr" value={value} onChange={(e) => setValue(e.target.value)} />
      </label>
      {!asset && (
        <label className="field">
          <span>{t('treasury.location.legacyRef')}</span>
          <input name="legacyRef" maxLength={80} dir="ltr" value={legacyRef} onChange={(e) => setLegacyRef(e.target.value)} />
          <small className="muted">{t('treasury.location.legacyNote')}</small>
        </label>
      )}
      <label className="field">
        <span>{t('assets.note')}</span>
        <input name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function RemoveDialog({ asset, today, onClose }: { asset: AssetRow; today: string; onClose: () => void }) {
  const { t } = useTranslation()
  const remove = useRemoveAsset()
  const [on, setOn] = useState(today)
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('assets.remove')}
      subtitle={t('assets.removeNote', { name: asset.name })}
      submitLabel={t('assets.remove')}
      submitting={remove.isPending}
      problem={problem}
      onSubmit={() =>
        remove.mutate({ id: asset.id, on, reason: reason.trim() }, { onSuccess: onClose, onError: (e) => setProblem(treasuryRefusal(e, t, { asset: t('assets.changed') })) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('assets.removedOn')}</span>
        <input name="on" type="date" required min={asset.purchasedOn} max={today} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('assets.why')}</span>
        <input name="reason" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
