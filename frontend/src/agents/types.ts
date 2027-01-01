import type { Currency, Money } from '../lib/format'
import type { MarketRef } from './markets'

export type AgentStatus = 'Active' | 'Suspended'
export type AgentListFilter = 'All' | 'MissingReceipts' | 'Active' | 'Suspended'
export type InstallmentStatus = 'Upcoming' | 'AwaitingReceipt' | 'PendingReview' | 'Rejected' | 'Confirmed'
export type ReceiptStatus = 'Pending' | 'Confirmed' | 'Rejected'
/** AwaitingCertificate: recorded, but owed only once the student certificate is uploaded. */
/** The agent's share: entered by the account owner, approved by accounting, asked for, then paid on the CEO's approval. */
export type CommissionStatus = 'Entered' | 'Due' | 'AwaitingCertificate' | 'PayoutRequested' | 'Paid'

/** The pill colour for each step of the agent's share. */
export const commissionStatusPill: Record<CommissionStatus, string> = {
  Entered: 'muted',
  AwaitingCertificate: 'muted',
  Due: 'warn',
  PayoutRequested: 'info',
  Paid: 'ok',
}
export type AgentTransferStatus = 'Pending' | 'Approved' | 'Rejected'

export interface NamedRef {
  id: string
  name: string
}
export type AgentDocumentType =
  | 'AgencyContract'
  | 'IdentityDocument'
  | 'CommercialRegistration'
  | 'BankDetails'
  | 'PayoutReceipt'
  | 'Other'

export const documentTypes: AgentDocumentType[] = [
  'AgencyContract',
  'IdentityDocument',
  'CommercialRegistration',
  'BankDetails',
  'PayoutReceipt',
  'Other',
]

export interface FileInfo {
  id: string
  fileName: string
  contentType: string
  sizeBytes: number
}

export interface AgentListItem {
  id: string
  fullName: string
  city: string
  country: string
  phone: string
  status: AgentStatus
  studentCount: number
  missingReceipts: number
  pendingReview: number
  commissionsDue: Money[]
  market: MarketRef | null
  owner: NamedRef | null
  /** Another market's agent: name and owner only, no profile. */
  limited: boolean
  /** The main agent this one works under. */
  parent?: NamedRef | null
}

export interface AgentsSummary {
  activeAgents: number
  suspendedAgents: number
  pendingReview: number
  missingReceipts: number
  agentsWithMissingReceipts: number
  commissionsDue: Money[]
}

export interface AgentProfile {
  id: string
  fullName: string
  country: string
  city: string
  phone: string
  email: string | null
  status: AgentStatus
  contractStartsOn: string | null
  contractEndsOn: string | null
  notes: string | null
  studentCount: number
  newStudentsThisMonth: number
  missingReceipts: number
  pendingReview: number
  dueCommissionCount: number
  commissionsDue: Money[]
  installmentCount: number
  documentCount: number
  commissionCount: number
  hasLogo?: boolean
  market: MarketRef | null
  owner: NamedRef | null
  owners: AgentOwnerRow[] | null
  pendingTransfer: AgentTransferRow | null
  canTransfer: boolean
  canApproveTransfer: boolean
  canChangeMarket: boolean
  /** The signed-in user sees the agent's own commission table. */
  canSeeRates: boolean
  /** One sign-in for each of the agent's staff who uses the portal. */
  logins: { id: string; fullName: string; email: string; isActive: boolean }[]
  contacts: AgentContact[]
  parent: NamedRef | null
  subAgents: { id: string; fullName: string; status: AgentStatus; studentCount: number }[]
}

/** Someone who works for the agent; the account stays the agent's. */
export interface AgentContact {
  id: string
  fullName: string
  jobTitle: string | null
  phone: string
  email: string | null
}

/** One owner's period on the account, newest first. */
export interface AgentOwnerRow {
  owner: NamedRef
  startedAt: string
  endedAt: string | null
  reason: string | null
  appliesFromYear: number
  approvedBy: string | null
}

export interface AgentTransferRow {
  id: string
  agentId: string
  agentName: string
  from: NamedRef | null
  to: NamedRef
  reason: string
  appliesFromYear: number
  requestedBy: string
  requestedAt: string
  status: AgentTransferStatus
  reviewedBy: string | null
  reviewedAt: string | null
  reviewNote: string | null
}

export interface OwnerOption {
  id: string
  name: string
  position: string | null
}

export interface SaveAgentRequest {
  fullName: string
  country: string
  city: string
  phone: string
  email: string | null
  contractStartsOn: string | null
  contractEndsOn: string | null
  notes: string | null
  /** The agent's market; left out when it stays as it is. */
  marketId?: string | null
  /** The main agent this one works under; null for none. */
  parentId: string | null
  /** The first owner, when adding (the person adding it when empty). */
  ownerId?: string | null
}

export interface Receipt {
  id: string
  paidOn: string
  amountPaid: Money
  submittedAt: string
  status: ReceiptStatus
  rejectionReason: string | null
  reviewedAt: string | null
  /** Null in the portal when another agent sent the receipt (the student was theirs then). */
  file: FileInfo | null
}

export interface InstallmentRow {
  id: string
  studentName: string
  universityName: string
  number: number
  amount: Money
  dueOn: string
  status: InstallmentStatus
  daysOverdue: number
  latestReceipt: Receipt | null
}

export interface AgentDocumentRow {
  id: string
  type: AgentDocumentType
  title: string
  uploadedAt: string
  file: FileInfo
}

export interface AgentDocuments {
  documents: AgentDocumentRow[]
  missingRequired: AgentDocumentType[]
}

export interface CommissionRow {
  id: string
  studentName: string
  universityName: string
  amount: Money
  status: CommissionStatus
  paidOn: string | null
  /** Still owed: less what was set against a grant or an advance. */
  remaining: number
  /** The registration behind it was cancelled: the share is owed to nobody, and one already paid is a difference to review. */
  registrationCancelled?: boolean
}

/** A row on the agent's commissions tab, for staff. */
export interface StaffCommissionRow extends CommissionRow {
  enrollmentId: string
  studentId: string
  enteredBy: string | null
  approvedBy: string | null
  canApprove: boolean
  /** What Everest gets on the same registration (for those who manage commissions). */
  everestCommission: Money | null
  /** How far the share is above Everest's commission now: a difference to review, never a debt. */
  difference: Money | null
  everestReducedOn: string | null
  everestUnderReview: boolean
  /** What the company owes the agent for it, in the treasury. */
  obligationId: string | null
  /** What the agent's own table gave when the share was entered, and why the share isn't that. */
  agreed?: Money | null
  differenceReason?: string | null
}

export type AgentRateKind = 'Fixed' | 'PercentOfEverest' | 'PercentOfFee'
export const agentRateKinds: AgentRateKind[] = ['Fixed', 'PercentOfEverest', 'PercentOfFee']

/** A line of the agent's own commission table: for a program, a university, or everything. */
export interface AgentRate {
  id: string
  university: NamedRef | null
  program: NamedRef | null
  kind: AgentRateKind
  value: number
  currency: Currency | null
  startsOn: string
  endsOn: string | null
  note: string | null
}

export interface SaveAgentRate {
  id?: string
  universityId: string | null
  programId: string | null
  kind: AgentRateKind
  value: number
  currency: Currency | null
  startsOn: string
  endsOn: string | null
  note: string | null
}

/** What the table gives for a registration. No amount while it can't be worked out: `unknown` says what is missing. */
export interface AgreedShare {
  kind: AgentRateKind
  rate: number
  amount: Money | null
  unknown: 'everest' | 'fee' | null
}

export interface StaffCommissions {
  rows: StaffCommissionRow[]
  canEnter: boolean
  canRequestPayout: boolean
  canApprovePayout: boolean
  /** A payout was asked for and the viewer may take the request back. */
  canWithdrawPayout: boolean
}

/** The payout: each currency comes out of one safe or account. */
export interface ApprovePayout {
  from: { currency: Currency; locationId: string; usdRate: number | null }[]
  note: string | null
  /** Who took the money in hand, when it was not the agent themself. */
  actualRecipient: string | null
}

export interface PayoutResult {
  count: number
  total: Money[]
  held: number
}

export interface ReportMonth {
  year: number
  month: number
  newStudents: number
  receiptsUploaded: number
  commissions: Money[]
}

export interface AgentReport {
  confirmedInstallments: number
  totalCommissions: Money[]
  studentCount: number
  months: ReportMonth[]
}
