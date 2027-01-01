import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from '../lib/api'
import { parseAmount, todayIso } from '../lib/format'
import { refused } from '../lib/refusal'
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

/** What the inputs' own rules can't say about a sale. */
export const saleCheck = (d: SaleDraft, t: TFunction) => ({
  price: parseAmount(d.price) === null && t('form.amount'),
  directCosts: !!d.directCosts.trim() && parseAmount(d.directCosts) === null && t('form.amount'),
})

const refusedFields = [
  'movementId',
  'offsetObligationId',
  'buyerId',
  'application',
  'sale',
  'soldOn',
  'source',
  'universityId',
  'partnerId',
  'agreementId',
  'allowedAttempts',
  'attempt',
  'validUntil',
  'legacyRef',
] as const

/** Why the API refused something about a grant, by field. `known` adds what only one form can say. */
export function grantProblem(e: unknown, t: TFunction, known: Record<string, string> = {}): FormProblem {
  if (e instanceof ApiError) {
    if (e.code === 'stale') return { text: t('grants.errors.stale') }
    if (e.code === 'legacy_ref_used') return { fields: { legacyRef: t('grants.errors.legacyUsed') } }
    if (e.code === 'backdate_not_allowed') return { text: t('grants.errors.backdate') }
    if (e.code === 'period_closed') return { text: t('grants.errors.closed') }
    if (e.status === 403) return { text: t('grants.errors.forbidden') }
  }
  const reasons = Object.fromEntries(refusedFields.map((f) => [f, t(`grants.errors.fields.${f}`)]))
  return refused(e, t, { ...reasons, grant: t('grants.errors.invalid'), ...known })
}

/** The same for a sale: its codes are about the price, the day, or what pays it. */
export function saleProblem(e: unknown, t: TFunction, kind: GrantSaleKind): FormProblem {
  if (e instanceof ApiError) {
    if (e.code === 'loss_approval_required') return { fields: { price: t('grants.errors.lossApproval') } }
    if (e.code === 'exceeds_balance') {
      const text = t('grants.errors.exceeds', { available: e.details.available })
      return { fields: { [kind === 'Offset' ? 'offsetObligationId' : 'movementId']: text } }
    }
    if (e.code === 'commission_held') return { fields: { offsetObligationId: t('treasury.errors.commission_held') } }
    if (e.code === 'backdate_not_allowed') return { fields: { soldOn: t('grants.errors.backdate') } }
    if (e.code === 'period_closed') return { fields: { soldOn: t('grants.errors.closed') } }
  }
  return grantProblem(e, t)
}
