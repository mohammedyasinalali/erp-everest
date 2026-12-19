import type { AgentDocumentType } from '../agents/types'

export const categories = ['Agent', 'Employee', 'University', 'Company', 'Handover', 'CompanyInfo', 'Receipt'] as const
export type DocumentCategory = (typeof categories)[number]

export const states = ['EndingSoon', 'Ended', 'Active', 'Open'] as const
export type DocumentState = (typeof states)[number]

export type DocumentSource = 'document' | 'agent'

export interface DocumentItem {
  source: DocumentSource
  id: string
  category: DocumentCategory
  title: string
  party: string | null
  startsOn: string | null
  endsOn: string | null
  state: DocumentState
  daysLeft: number | null
}

export interface DocumentPageResult {
  items: DocumentItem[]
  total: number
  page: number
  pageSize: number
}

export interface DocumentFile {
  id: string
  fileName: string
  contentType: string
  sizeBytes: number
}

export interface DocumentVersionRow {
  /** Null when the version is a link to cloud storage; then `url` is set. */
  file: DocumentFile | null
  url: string | null
  startsOn: string | null
  endsOn: string | null
  uploadedAt: string
}

export interface DocumentDetails {
  item: DocumentItem
  partyId: string | null
  agentDocumentType: AgentDocumentType | null
  file: DocumentFile | null
  uploadedBy: string | null
  uploadedAt: string
  oldVersions: DocumentVersionRow[]
  archived: boolean
  archiveReason: string | null
  /** DOC-000123; null for an agent's paper. */
  code: string | null
  /** Where the current version is kept when it is a cloud link. */
  url: string | null
  links: DocumentLinkRow[]
  secret: boolean
  /** False for someone who only reads a secret document through a grant. */
  canEdit: boolean
  canArchive: boolean
  /** The CEO: moves it in and out of the secret archive and names who may read it. */
  canManageSecret: boolean
}

/** One student a document belongs to: a receipt can cover many (R10-01). */
export interface DocumentLinkRow {
  id: string
  kind: 'Student'
  targetId: string
  code: string
  name: string
}

/** One person the CEO let read one secret document, until a time (R10-02). */
export interface DocumentGrantRow {
  id: string
  user: { id: string; name: string }
  grantedAt: string
  endsAt: string
  reason: string | null
  inForce: boolean
  revokedAt: string | null
}

export interface PartyOption {
  id: string
  name: string
}

export interface DocumentFilters {
  category: DocumentCategory | ''
  state: DocumentState | ''
  search: string
  archived: boolean
  page: number
}
