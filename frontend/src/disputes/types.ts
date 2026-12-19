import type { NamedRef } from '../students/types'

export type ClaimantKind = 'Agent' | 'Consultant'
export type DisputeStatus = 'Open' | 'Resolved'
export type DisputeAuthority = 'SalesManager' | 'Management'

export interface ClaimRow {
  id: string
  kind: ClaimantKind
  claimant: NamedRef
  submittedOn: string
  evidence: string | null
  isIncumbent: boolean
}

/** Two sources claiming one application (R03-03). */
export interface DisputeView {
  id: string
  applicationId: string
  applicationCode: string
  student: NamedRef
  university: string
  protectionDays: number | null
  status: DisputeStatus
  authority: DisputeAuthority
  note: string | null
  openedBy: NamedRef
  openedAt: string
  claims: ClaimRow[]
  suggestedClaimId: string
  winnerClaimId: string | null
  decision: string | null
  resolvedBy: NamedRef | null
  resolvedAt: string | null
  canResolve: boolean
}

export interface OpenDispute {
  claimantKind: ClaimantKind
  claimantId: string
  submittedOn: string
  evidence: string | null
  incumbentSubmittedOn: string | null
  note: string | null
}
