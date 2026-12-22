import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../../agents/api'
import { useGrantOffsets, useGrantReceipts } from '../../grants/api'
import type { SaleDraft } from '../../grants/sale'
import { buyers, saleKinds, type GrantBuyer, type GrantSaleKind } from '../../grants/types'
import { formatDate, formatMoney, todayIso, type Currency } from '../../lib/format'

export function SaleFields({ draft, onChange, currency }: { draft: SaleDraft; onChange: (d: SaleDraft) => void; currency: Currency }) {
  const { t, i18n } = useTranslation()
  const [search, setSearch] = useState('')
  const set = (patch: Partial<SaleDraft>) => onChange({ ...draft, ...patch })
  const agents = useAgents('All', search, { enabled: draft.buyer === 'Agent' })
  const receipts = useGrantReceipts(currency, draft.kind === 'Paid')
  const offsets = useGrantOffsets(draft.kind === 'Offset' ? draft.agentId : '', currency)
  const money = (amount: number) => formatMoney({ amount, currency }, i18n.language)
  // Only an agent can buy on credit or against its balance.
  const kinds = draft.buyer === 'Agent' ? saleKinds : (['Paid'] as const)

  return (
    <>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.sell.buyer')}</span>
          <select
            name="buyer"
            value={draft.buyer}
            onChange={(e) => {
              const buyer = e.target.value as GrantBuyer
              set({ buyer, kind: buyer === 'Agent' ? draft.kind : 'Paid', offsetId: '' })
            }}
          >
            {buyers.map((b) => (
              <option key={b} value={b}>
                {t(`grants.buyers.${b}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('grants.sell.kind')}</span>
          <select name="kind" value={draft.kind} onChange={(e) => set({ kind: e.target.value as GrantSaleKind })}>
            {kinds.map((k) => (
              <option key={k} value={k}>
                {t(`grants.kinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <p className="muted">{t(`grants.kindNotes.${draft.kind}`)}</p>
      {draft.buyer === 'Agent' && (
        <div className="toolbar">
          <label className="field">
            <span>{t('grants.sell.findAgent')}</span>
            <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('grants.buyers.Agent')}</span>
            <select name="buyerId" required value={draft.agentId} onChange={(e) => set({ agentId: e.target.value, offsetId: '' })}>
              <option value="">—</option>
              {(agents.data ?? []).filter((a) => !a.limited).map((a) => (
                <option key={a.id} value={a.id}>
                  {a.fullName}
                </option>
              ))}
            </select>
          </label>
        </div>
      )}
      {draft.buyer === 'Other' && (
        <label className="field">
          <span>{t('grants.sell.buyerName')}</span>
          <input name="buyerName" required maxLength={500} value={draft.buyerName} onChange={(e) => set({ buyerName: e.target.value })} />
        </label>
      )}
      <label className="field">
        <span>{draft.buyer === 'Student' ? t('grants.sell.applicationRequired') : t('grants.sell.application')}</span>
        <input
          name="application"
          dir="ltr"
          maxLength={40}
          required={draft.buyer === 'Student'}
          value={draft.application}
          onChange={(e) => set({ application: e.target.value })}
        />
      </label>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.sell.price')}</span>
          <input name="price" required inputMode="decimal" dir="ltr" value={draft.price} onChange={(e) => set({ price: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('grants.sell.directCosts')}</span>
          <input name="directCosts" inputMode="decimal" dir="ltr" value={draft.directCosts} onChange={(e) => set({ directCosts: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('grants.sell.soldOn')}</span>
          <input name="soldOn" type="date" max={todayIso()} value={draft.soldOn} onChange={(e) => set({ soldOn: e.target.value })} />
        </label>
      </div>
      {draft.kind === 'Paid' && (
        <label className="field">
          <span>{t('grants.sell.receipt')}</span>
          <select name="movementId" required value={draft.movementId} onChange={(e) => set({ movementId: e.target.value })}>
            <option value="">—</option>
            {(receipts.data ?? []).map((r) => (
              <option key={r.id} value={r.id}>
                {`${formatDate(r.on, i18n.language)} · ${r.party ?? '—'} · ${t('grants.sell.free')} ${money(r.free)}`}
              </option>
            ))}
          </select>
        </label>
      )}
      {draft.kind === 'Deferred' && (
        <div className="toolbar">
          <label className="field">
            <span>{t('grants.sell.document')}</span>
            <input name="documentRef" required maxLength={500} value={draft.documentRef} onChange={(e) => set({ documentRef: e.target.value })} />
          </label>
          <label className="field">
            <span>{t('grants.sell.dueOn')}</span>
            <input name="dueOn" type="date" min={draft.soldOn || todayIso()} value={draft.dueOn} onChange={(e) => set({ dueOn: e.target.value })} />
          </label>
        </div>
      )}
      {draft.kind === 'Offset' && (
        <label className="field">
          <span>{t('grants.sell.offset')}</span>
          <select name="offsetObligationId" required value={draft.offsetId} onChange={(e) => set({ offsetId: e.target.value })}>
            <option value="">{draft.agentId && offsets.data?.length === 0 ? t('grants.sell.noOffsets') : '—'}</option>
            {(offsets.data ?? []).map((o) => (
              <option key={o.id} value={o.id}>
                {`${formatDate(o.openedOn, i18n.language)} · ${o.reason} · ${money(o.balance)}`}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" maxLength={1000} value={draft.note} onChange={(e) => set({ note: e.target.value })} />
      </label>
    </>
  )
}
