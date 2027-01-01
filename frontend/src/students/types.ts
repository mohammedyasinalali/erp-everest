import type { ApplicantDetails, ApplicationRow, Gender, StudentFile } from '../applications/types'
import type { AgreedShare, CommissionStatus, InstallmentStatus, Receipt } from '../agents/types'
import type { Currency, Money } from '../lib/format'
import type { Degree } from '../programs/types'

export type StudentListFilter = 'All' | 'Direct' | 'MissingReceipts' | 'PendingReview' | 'MissingPapers'

export interface NamedRef {
  id: string
  name: string
}

export interface StudentListItem {
  id: string
  code: string
  fullName: string
  nationality: string | null
  phone: string | null
  agent: NamedRef | null
  universities: string[]
  installments: number
  missingReceipts: number
  pendingReview: number
  nextDueOn: string | null
  /** Required papers still missing for the degree they want. */
  missingPapers: number
}

export interface StudentsSummary {
  total: number
  direct: number
  withMissingReceipts: number
  receiptsToReview: number
}

export interface StudentInstallment {
  id: string
  number: number
  amount: Money
  dueOn: string
  status: InstallmentStatus
  daysOverdue: number
  latestReceipt: Receipt | null
  canEdit: boolean
  canDelete: boolean
}

export interface EnrollmentView {
  id: string
  university: NamedRef
  program: string | null
  enrolledOn: string
  commission: {
    amount: Money
    status: CommissionStatus
    paidOn: string | null
    agent: NamedRef
    /** What the agent's own table gave when the share was entered, and why the share isn't that. */
    agreed?: Money | null
    differenceReason?: string | null
  } | null
  /** Whose book the profit counts in: the agent's account owner at the first confirmed payment. */
  creditedTo?: string | null
  /** Made from an application: its university and program are changed there. */
  fromApplication?: boolean
  installments: StudentInstallment[]
  total: Money[]
  paid: Money[]
  canDelete: boolean
  /** The viewer enters the agent's share on it (the agent's account owner, the deputy, the CEO). */
  canSetCommission: boolean
  /** The agent a share on it is for: the one it was recorded for, otherwise the agent it came through, who isn't always the student's. */
  shareAgent?: NamedRef | null
  /** What the agent's own commission table gives for this registration, for whoever enters the share. */
  agreed?: AgreedShare | null
  /** Cancelled with its application: kept as it was, counted nowhere, and nothing on it changes. */
  cancelled?: { at: string; by: string | null; reason: string } | null
  /** The viewer takes the unpaid share off a cancelled registration: the one thing still done on it. */
  canClearCommission?: boolean
}

export interface StudentProfile {
  id: string
  fullName: string
  firstName: string
  lastName: string | null
  nationality: string | null
  passportNumber: string | null
  phone: string | null
  email: string | null
  agent: NamedRef | null
  createdAt: string
  enrollments: EnrollmentView[]
  code: string
  passportCountry: string | null
  birthDate: string | null
  files: StudentFile[]
  applications: ApplicationRow[]
  canChangePassport: boolean
  /** The viewer changes the student's details: those allowed to, or the employee responsible for the student. */
  canEdit: boolean
  /** The viewer gives the student to another agent: before the first application, then the deputy and the CEO. */
  canMoveAgent: boolean
  /** A registration added by hand is an old one, dated before this day: the day the books opened. Null while they aren't open. */
  handRegistrationsBefore?: string | null
  /** The viewer enters the agent's share when registering the student (the agent's account owner). */
  canSetCommission: boolean
  /** The student's ID in the old Excel files, when they came from an import. */
  legacyCode?: string | null
  applicant: ApplicantDetails
  /** The employee the student is with, and everyone who had them, newest first. */
  responsible?: NamedRef | null
  responsibles?: ResponsibleRow[] | null
  /** The viewer gives the student to someone else. */
  canAssign?: boolean
  /** The viewer sees the agent's page too, not only this student of theirs. */
  canOpenAgent?: boolean
}

/** One employee's time with the student. */
export interface ResponsibleRow {
  employee: NamedRef
  startedAt: string
  endedAt: string | null
  /** Who gave them the student; null when it came with the inquiry. */
  setBy: string | null
}

export interface SaveStudentRequest {
  firstName: string
  lastName: string
  nationality: string | null
  passportNumber: string | null
  passportCountry: string | null
  birthDate: string | null
  phone: string | null
  email: string | null
  agentId: string | null
  degree: Degree | null
  gender: Gender | null
  fatherName: string | null
  motherName: string | null
}

export interface InstallmentInput {
  amount: number
  currency: Currency
  dueOn: string
}

export interface University {
  id: string
  name: string
  country: string
  city: string | null
  students: number
  hasLogo?: boolean
  /** Days the university protects the first source of an application (R03-03); null for no limit. */
  protectionDays?: number | null
}
