import type { LiquidityLine } from '../treasury/types'
import type { Currency, Money } from '../lib/format'

export type Period = 'day' | 'month' | 'year' | 'season' | 'custom'

export const periods: Period[] = ['day', 'month', 'year', 'season', 'custom']

export type Metric =
  | 'applications'
  | 'applicants'
  | 'registrations'
  | 'people'
  | 'collections'
  | 'profit'
  | 'receivables'
  | 'commitments'
  | 'shares'
  | 'payouts'
  | 'netAssets'
  | 'liquidity'
  | 'aging'

export const metrics: Metric[] = [
  'applications',
  'applicants',
  'registrations',
  'people',
  'collections',
  'profit',
  'receivables',
  'commitments',
  'shares',
  'payouts',
  'netAssets',
  'liquidity',
  'aging',
]

export interface PeriodFilter {
  period?: Period
  season?: string
  from?: string
  to?: string
  /** A market's id, or `noMarket`. */
  market?: string
  currency?: Currency
}

/** The students and agents of no market, such as the direct students. */
export const noMarket = 'none'

export interface SeasonRow {
  id: string
  name: string
  startsOn: string
  endsOn: string
  target: number
}

export interface SeasonView extends SeasonRow {
  day: number
  length: number
  daysLeft: number
}

export interface CommitmentLine {
  status: 'Due' | 'PayoutRequested'
  amount: Money
  count: number
}

export type ApprovalKind =
  | 'CommissionsToReview'
  | 'ClaimsOpen'
  | 'SharesToApprove'
  | 'PayoutsRequested'
  | 'OffersPending'
  | 'LeaveRequests'
  | 'ReceiptsToReview'
  | 'TransfersPending'

export interface ApprovalItem {
  kind: ApprovalKind
  count: number
  link: string
}

/** What the company owns less what it owes, before the founder's own account. */
export interface NetAssetsLine {
  currency: Currency
  cash: number
  owedToUs: number
  commissions: number
  grants: number
  assets: number
  owedByUs: number
  total: number
}

export type NetAssetsPart = 'Cash' | 'OwedToUs' | 'Commissions' | 'Grants' | 'Assets' | 'OwedByUs'

export type AgingGroup = 'OwedToUs' | 'Commissions' | 'OwedByUs'

/** Each amount is in exactly one column, by how late it is. */
export const agingColumns = ['notDue', 'late30', 'late60', 'late90', 'older', 'noDate', 'total'] as const

/** How late what is still open is, in one currency (R08-03). */
export type AgingLine = { group: AgingGroup; currency: Currency } & Record<(typeof agingColumns)[number], number>

export interface CollectionLine {
  currency: Currency
  cash: number
  restrictedBalance: number
  scholarships: number
  total: number
}

export interface ProfitLine {
  currency: Currency
  partner: number
  confirmed: number
  agentShares: number
  cashback: number
  /** What students' services cost beyond what they paid for them. */
  services: number
  profit: number
}

export interface Counts {
  applications: number
  applicants: number
  registrations: number
  registeredPeople: number
}

export interface Pace {
  achieved: number
  remaining: number
  requiredDaily: number | null
  shortfall: number
  reached: boolean
}

export interface TargetView {
  target: number
  daysLeft: number
  ended: boolean
  people: Pace
  registrations: Pace
}

export type ComparedMetric = 'applications' | 'applicants' | 'registrations' | 'people'

export interface MetricChange {
  metric: ComparedMetric
  current: number
  previous: number | null
  difference: number | null
  percent: number | null
}

export interface Comparison {
  span: 'Day' | 'Month' | 'Year' | 'Season'
  from: string
  to: string
  previousFrom: string | null
  previousTo: string | null
  unavailable: 'noData' | 'noPreviousSeason' | 'notStarted' | null
  metrics: MetricChange[]
}

export interface ManagementSummary {
  generatedAt: string
  today: string
  period: Period
  from: string
  to: string
  season: SeasonView | null
  seasons: SeasonRow[]
  dataSince: string | null
  /** Old saved reports have no lines and say "finance": the treasury didn't exist yet. */
  liquidity: { available: boolean; unavailable: string | null; lines?: LiquidityLine[] }
  /** Missing from a daily report saved before it existed. */
  netAssets?: NetAssetsLine[]
  commitments: CommitmentLine[]
  approvals: ApprovalItem[]
  receivables: { confirmed: Money[]; expected: Money[] }
  collections: CollectionLine[]
  profit: ProfitLine[]
  counts: Counts
  target: TargetView | null
  comparisons: Comparison[]
  /** Missing from a daily report saved before it existed. */
  aging?: AgingLine[]
}

export interface DetailRow {
  title: string
  subtitle: string | null
  date: string | null
  amount: Money | null
  link: string
  /** Which part of the figure it belongs to, when it has several. */
  part?: NetAssetsPart | AgingGroup | ReceivablePart | null
}

/** What a partner owes was confirmed, which is what the card counts, or is only expected as it was entered. */
export type ReceivablePart = 'Confirmed' | 'Expected'

/** One part of a list that holds more than its card counts, totalled by itself. */
export interface DetailPart {
  part: ReceivablePart
  count: number
  sums: Money[]
}

export interface DetailsPage {
  metric: Metric
  from: string
  to: string
  count: number
  /** Equals the card with the same filters. */
  sums: Money[]
  rows: DetailRow[]
  /** Only for what partners owe: the confirmed part is the card, the expected one is apart. */
  parts?: DetailPart[] | null
}

export interface DailyReportRow {
  id: string
  date: string
  trigger: 'Scheduled' | 'Manual'
  generatedAt: string
  deliveredAt: string | null
  deliveryAttempts: number
  deliveryError: string | null
}

export interface DailyReportView {
  report: DailyReportRow
  content: ManagementSummary
}

export interface AlertRow {
  id: string
  kind: string
  data: Record<string, string>
  link: string | null
  at: string
  by: string | null
  policyVersion: number | null
}

export interface AlertPolicy {
  version: number
  largeAmounts: Partial<Record<Currency, number>>
  setBy: string | null
  setAt: string | null
}

export interface SaveSeason {
  name: string
  startsOn: string
  endsOn: string
  target: number
}

/** Query string for a filter, leaving out what isn't set. */
export function filterQuery(f: PeriodFilter): string {
  const params = new URLSearchParams()
  if (f.period) params.set('period', f.period)
  if (f.season) params.set('season', f.season)
  if (f.period === 'custom') {
    if (f.from) params.set('from', f.from)
    if (f.to) params.set('to', f.to)
  }
  if (f.market) params.set('market', f.market)
  if (f.currency) params.set('currency', f.currency)
  return params.toString()
}

/** The filters in the page's address, the reverse of `filterQuery`. */
export function readFilter(params: URLSearchParams): PeriodFilter {
  const get = (key: string) => params.get(key) ?? undefined
  return {
    period: get('period') as Period | undefined,
    season: get('season'),
    from: get('from'),
    to: get('to'),
    market: get('market'),
    currency: get('currency') as Currency | undefined,
  }
}
