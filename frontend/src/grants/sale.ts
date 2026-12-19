import type { TFunction } from 'i18next'
import { ApiError } from '../lib/api'
import { parseAmount, todayIso } from '../lib/format'
import type { GrantBuyer, GrantSaleKind, SellGrant } from './types'

/** A sale as typed, before it's checked. */
export interface SaleDraft {
  kind: GrantSaleKind
  buyer: GrantBuyer
  agentId: string
  buyerName: string
  application: string
  price: string
  directCosts: string
  soldOn: string
  documentRef: string
  dueOn: string
  movementId: string
  offsetId: string
  note: string
}

export const emptySale: SaleDraft = {
  kind: 'Paid',
  buyer: 'Agent',
  agentId: '',
  buyerName: '',
  application: '',
  price: '',
  directCosts: '',
  soldOn: todayIso(),
  documentRef: '',
  dueOn: '',
  movementId: '',
  offsetId: '',
  note: '',
}

/**
 * The request for a sale, or null while something it needs is missing: who bought it, the price, and how it's paid
 * (a receipt on the spot, a document for credit, or the agent balance for an offset). Only an agent buys on credit
 * or by offset (R06-01: no reservation without payment).
 */
export function saleBody(d: SaleDraft): SellGrant | null {
  const price = parseAmount(d.price)
  const costs = d.directCosts.trim() ? parseAmount(d.directCosts) : 0
  const text = (s: string) => s.trim() || null
  if (price === null || costs === null) return null
  if (d.buyer === 'Agent' && !d.agentId) return null
  if (d.buyer === 'Student' && !d.application.trim()) return null
  if (d.buyer === 'Other' && !d.buyerName.trim()) return null
  if (d.kind !== 'Paid' && d.buyer !== 'Agent') return null
  if (d.kind === 'Paid' && !d.movementId) return null
  if (d.kind === 'Deferred' && !d.documentRef.trim()) return null
  if (d.kind === 'Offset' && !d.offsetId) return null
  return {
    kind: d.kind,
    buyer: d.buyer,
    buyerId: d.buyer === 'Agent' ? d.agentId : null,
    buyerName: d.buyer === 'Other' ? d.buyerName.trim() : null,
    price,
    soldOn: d.soldOn || null,
    documentRef: d.kind === 'Deferred' ? text(d.documentRef) : null,
    directCosts: costs,
    application: text(d.application),
    movementId: d.kind === 'Paid' ? d.movementId : null,
    offsetObligationId: d.kind === 'Offset' ? d.offsetId : null,
    dueOn: d.kind === 'Deferred' ? d.dueOn || null : null,
    note: text(d.note),
  }
}

/** The API's refusal of a sale, in words. */
export function saleError(e: unknown, t: TFunction): string {
  if (e instanceof ApiError) {
    if (e.code === 'loss_approval_required') return t('grants.errors.lossApproval')
    if (e.code === 'exceeds_balance') return t('grants.errors.exceeds', { available: e.details.available })
    if (e.code === 'stale') return t('grants.errors.stale')
    if (e.code === 'backdate_not_allowed') return t('grants.errors.backdate')
    if (e.code === 'period_closed') return t('grants.errors.closed')
    if (e.status === 403) return t('grants.errors.forbidden')
    // The first field the API refused, in words; anything else is a rule of the sale (sold, expired, credit only to agents).
    const field = ['movementId', 'offsetObligationId', 'buyerId', 'application', 'sale', 'source', 'universityId', 'partnerId'].find(
      (f) => e.errors[f],
    )
    if (field) return t(`grants.errors.fields.${field}`)
    if (e.status === 400) return t('grants.errors.invalid')
  }
  return t('common.saveError')
}
