import type { Currency, Money } from '../lib/format'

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
/** Whose book an agent is in (R03-02). */
export type AgentPortfolio = 'Arab' | 'Iranian' | 'Founder'
export const portfolios: AgentPortfolio[] = ['Arab', 'Iranian', 'Founder']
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
  portfolio: AgentPortfolio | null
  owner: NamedRef | null
  /** The other market's agent shown to a market manager: name and owner only, no profile. */
  limited: boolean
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
  loginEmail: string | null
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
  portfolio: AgentPortfolio | null
  owner: NamedRef | null
  owners: AgentOwnerRow[] | null
  pendingTransfer: AgentTransferRow | null
  canTransfer: boolean
  canApproveTransfer: boolean
  canChangePortfolio: boolean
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
  portfolio?: AgentPortfolio | null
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
}

export interface StaffCommissions {
  rows: StaffCommissionRow[]
  canEnter: boolean
  canRequestPayout: boolean
  canApprovePayout: boolean
}

/** The payout: each currency comes out of one safe or account. */
export interface ApprovePayout {
  from: { currency: Currency; locationId: string; usdRate: number | null }[]
  note: string | null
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
