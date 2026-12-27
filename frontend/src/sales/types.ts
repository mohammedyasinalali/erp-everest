import type { Currency } from '../lib/format'
import type { NamedRef } from '../students/types'

export type LeadSource = 'Referral' | 'Broadcast' | 'Social' | 'Website' | 'WalkIn' | 'PhoneCall' | 'Other'
export type LeadStatus = 'New' | 'Contacted' | 'Negotiating' | 'Converted' | 'Lost'
export type OfferStatus = 'Approved' | 'PendingApproval' | 'Rejected'

export const leadSources: LeadSource[] = ['Referral', 'Broadcast', 'Social', 'Website', 'WalkIn', 'PhoneCall', 'Other']
export const leadStatuses: LeadStatus[] = ['New', 'Contacted', 'Negotiating', 'Converted', 'Lost']

export const leadPill: Record<LeadStatus, string> = {
  New: 'info',
  Contacted: 'muted',
  Negotiating: 'warn',
  Converted: 'ok',
  Lost: 'danger',
}

export const offerPill: Record<OfferStatus, string> = {
  Approved: 'ok',
  PendingApproval: 'warn',
  Rejected: 'danger',
}

export interface LeadRow {
  id: string
  fullName: string
  phone: string
  source: LeadSource
  status: LeadStatus
  interest: string | null
  followUpOn: string | null
  consultant: NamedRef
  isAttributed: boolean
  offerStatus: OfferStatus | null
  createdAt: string
  /** The offer's date passed while the inquiry is still open. */
  offerExpired: boolean
}

export interface LeadsPage {
  items: LeadRow[]
  total: number
  page: number
  pageSize: number
  followUpsDue: number
  offersPending: number
}

export interface LeadNote {
  id: string
  text: string
  by: string | null
  at: string
}

export interface Offer {
  id: string
  programId: string | null
  programName: string | null
  universityName: string | null
  currency: Currency
  basePrice: number
  minimumPrice: number
  firstPrice: number
  firstOfferedAt: string
  finalPrice: number
  discount: number
  cashback: number
  validUntil: string | null
  exception: string | null
  status: OfferStatus
  needsApproval: boolean
  offeredBy: string | null
  offeredAt: string
  decidedBy: string | null
  decidedAt: string | null
  decisionNote: string | null
  applicationId: string | null
  /** Its date passed while the inquiry is still open: it is made again before anything else. */
  expired: boolean
}

export interface LeadDetail {
  id: string
  fullName: string
  phone: string
  source: LeadSource
  status: LeadStatus
  interest: string | null
  followUpOn: string | null
  consultant: NamedRef
  broadcastRef: string | null
  referrerName: string | null
  referrerStudent: NamedRef | null
  isAttributed: boolean
  lostReason: string | null
  student: NamedRef | null
  studentCode: string | null
  convertedAt: string | null
  createdAt: string
  createdBy: string | null
  notes: LeadNote[]
  offer: Offer | null
  canReassign: boolean
  canApproveOffer: boolean
}

export interface SaveLead {
  fullName: string
  phone: string
  source: LeadSource
  interest: string | null
  followUpOn: string | null
  broadcastRef: string | null
  referrerName: string | null
  consultantId?: string | null
}

export interface ProgramPrice {
  programId: string
  programName: string
  universityName: string
  currency: Currency
  basePrice: number
  minimumPrice: number
  salesFloor: number | null
}

export interface SaveOffer {
  programId: string
  price: number
  cashback: number
  validUntil: string | null
  exception: string | null
  applicationId: string | null
}

/** `open` hides converted and lost inquiries. */
export type LeadView = 'open' | 'mine' | 'followups' | 'offers' | 'all'
