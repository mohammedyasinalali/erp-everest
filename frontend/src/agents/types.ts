import type { Money } from '../lib/format'

export type AgentStatus = 'Active' | 'Suspended'
export type AgentListFilter = 'All' | 'MissingReceipts' | 'Active' | 'Suspended'
export type InstallmentStatus = 'Upcoming' | 'AwaitingReceipt' | 'PendingReview' | 'Rejected' | 'Confirmed'
export type ReceiptStatus = 'Pending' | 'Confirmed' | 'Rejected'
export type CommissionStatus = 'Due' | 'Paid'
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
