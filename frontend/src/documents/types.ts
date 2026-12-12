import type { AgentDocumentType } from '../agents/types'

export const categories = ['Agent', 'Employee', 'University', 'Company', 'Handover', 'CompanyInfo'] as const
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
  file: DocumentFile
  startsOn: string | null
  endsOn: string | null
  uploadedAt: string
}

export interface DocumentDetails {
  item: DocumentItem
  partyId: string | null
  agentDocumentType: AgentDocumentType | null
  file: DocumentFile
  uploadedBy: string | null
  uploadedAt: string
  oldVersions: DocumentVersionRow[]
  archived: boolean
  archiveReason: string | null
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
