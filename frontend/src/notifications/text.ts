import type { TFunction } from 'i18next'
import { formatDate, formatMoney, type Currency } from '../lib/format'
import type { IconName } from '../components/Icon'

/** "2100" + "USD" → "$2,100" in the reader's language. */
function money(data: Record<string, string>, lang: string): string {
  const amount = Number(data.amount)
  return Number.isFinite(amount) && data.currency ? formatMoney({ amount, currency: data.currency as Currency }, lang) : ''
}

/** "850 USD; 300 EUR" → "$850 · €300". */
function totals(value: string | undefined, lang: string): string {
  if (!value) return ''
  return value
    .split(';')
    .map((part) => part.trim().split(' '))
    .filter(([amount, currency]) => amount && currency)
    .map(([amount, currency]) => formatMoney({ amount: Number(amount), currency: currency as Currency }, lang))
    .join(' · ')
}

function dates(data: Record<string, string>, lang: string): string {
  if (!data.from) return ''
  return data.from === data.to ? formatDate(data.from, lang) : `${formatDate(data.from, lang)} – ${formatDate(data.to, lang)}`
}

/** The sentence for a notification or reminder, built from its type and data. */
export function messageText(t: TFunction, kind: string, data: Record<string, string>, lang: string): string {
  const text = sentence(t, kind, data, lang)
  // Leave requests past the annual allowance are allowed; the admin deciding is warned.
  const overBy = Number(data.overBy)
  return overBy > 0 ? `${text} · ${t('leave.overBalance', { count: overBy })}` : text
}

function sentence(t: TFunction, kind: string, data: Record<string, string>, lang: string): string {
  // An alert's wording depends on what it is about (R12-03).
  const key = kind === 'Alert' ? `reports.alerts.kinds.${data.kind}`
    // A budget or an overrun the CEO decided reads differently approved or rejected (R08-02).
    : kind === 'BudgetDecided' || kind === 'OverrunDecided' ? `notifications.types.${kind}_${data.approved === 'true' ? 'approved' : 'rejected'}`
      // An offer's decision reads differently approved or rejected (R02-02).
      : kind === 'OfferDecided' ? `notifications.types.OfferDecided_${data.status === 'Approved' ? 'approved' : 'rejected'}`
        : `notifications.types.${kind}`
  return t(key, {
    ...data,
    money: money(data, lang),
    total: totals(data.total, lang),
    dates: dates(data, lang),
    document: data.party ? `${data.title} · ${data.party}` : (data.title ?? ''),
    date: data.date ? formatDate(data.date, lang, { withYear: true }) : '',
    matter: data.matter ? t(`attendance.matters.${data.matter}`) : '',
    day: data.day && data.matter ? formatDate(data.day, lang) : (data.day ?? ''),
    decision: data.decision ? t(`attendance.statuses.${data.decision}`) : '',
    claimReason: data.claimReason ? t(`partnerCommissions.claims.reasons.${data.claimReason}`) : '',
    claimDecision: data.claimDecision ? t(`partnerCommissions.claims.decisions.${data.claimDecision}`) : '',
    leaveType: data.type ? t(`leave.types.${data.type}`) : '',
    stage: data.stage ? t(`applications.stages.${data.stage}`) : '',
    collectionKind: data.collectionKind ? t(`partners.collections.${data.collectionKind}`) : '',
    fromPosition: data.from && kind === 'Alert' ? t(`positions.${data.from}`, { defaultValue: data.from }) : '',
    toPosition: data.to && kind === 'Alert' ? t(`positions.${data.to}`, { defaultValue: data.to }) : '',
    transferStatus: data.status ? t(`agents.owner.statuses.${data.status}`) : '',
    permissions: data.permissions
      ? new Intl.ListFormat(lang).format(data.permissions.split(' ').map((p) => t(`permissions.${p}`, { defaultValue: p })))
      : '',
    count: data.count !== undefined ? Number(data.count) : data.days !== undefined ? Number(data.days) : undefined,
    days: data.days !== undefined ? Number(data.days) : undefined,
    daysLeft: data.daysLeft !== undefined ? Number(data.daysLeft) : undefined,
    oldestDays: data.oldestDays !== undefined ? Number(data.oldestDays) : undefined,
    // A cash count's difference, signed: "-$50" (R07-05).
    differenceMoney:
      data.difference !== undefined && data.currency
        ? formatMoney({ amount: Number(data.difference), currency: data.currency as Currency }, lang)
        : '',
  })
}

const icons: Record<string, { icon: IconName; tone: 'warn' | 'info' | 'ok' }> = {
  ReceiptUploaded: { icon: 'receipt', tone: 'info' },
  ReceiptConfirmed: { icon: 'check', tone: 'ok' },
  ReceiptRejected: { icon: 'alert', tone: 'warn' },
  CommissionsPaid: { icon: 'coins', tone: 'ok' },
  LeaveRequested: { icon: 'calendar', tone: 'info' },
  LeaveApproved: { icon: 'check', tone: 'ok' },
  LeaveRejected: { icon: 'alert', tone: 'warn' },
  LeaveRequest: { icon: 'calendar', tone: 'info' },
  ReceiptToReview: { icon: 'receipt', tone: 'info' },
  OverdueReceipts: { icon: 'alert', tone: 'warn' },
  ContractEnding: { icon: 'file', tone: 'warn' },
  DocumentEnding: { icon: 'file', tone: 'warn' },
  TaskAssigned: { icon: 'check', tone: 'info' },
  TaskAwaitingApproval: { icon: 'check', tone: 'warn' },
  TaskCompleted: { icon: 'check', tone: 'ok' },
  TaskApproved: { icon: 'check', tone: 'ok' },
  TaskReturned: { icon: 'alert', tone: 'warn' },
  StudentAssigned: { icon: 'file', tone: 'info' },
  ApplicationSubmitted: { icon: 'file', tone: 'info' },
  ApplicationStageChanged: { icon: 'file', tone: 'info' },
  ApplicationChanged: { icon: 'alert', tone: 'warn' },
  ApplicationCancelled: { icon: 'alert', tone: 'warn' },
  CertificateUploaded: { icon: 'file', tone: 'warn' },
  ApplicationRouteWithdrawn: { icon: 'alert', tone: 'warn' },
  ApplicationRouteChanged: { icon: 'alert', tone: 'warn' },
  OfferApprovalNeeded: { icon: 'file', tone: 'warn' },
  OfferDecided: { icon: 'check', tone: 'info' },
  AgentTransferRequested: { icon: 'alert', tone: 'warn' },
  AgentTransferReviewed: { icon: 'check', tone: 'ok' },
  Alert: { icon: 'alert', tone: 'warn' },
  DailyReportReady: { icon: 'file', tone: 'info' },
  CashTransferIncoming: { icon: 'receipt', tone: 'warn' },
  PersonalFundingRequested: { icon: 'alert', tone: 'warn' },
  BudgetApprovalNeeded: { icon: 'alert', tone: 'warn' },
  BudgetDecided: { icon: 'check', tone: 'ok' },
  OverrunRequested: { icon: 'alert', tone: 'warn' },
  OverrunDecided: { icon: 'check', tone: 'ok' },
  GrantLossRequested: { icon: 'alert', tone: 'warn' },
  GrantLossApproved: { icon: 'check', tone: 'ok' },
  AdvanceLate: { icon: 'alert', tone: 'warn' },
  SourceDisputeOpened: { icon: 'alert', tone: 'warn' },
  SourceDisputeResolved: { icon: 'check', tone: 'ok' },
  CommissionClaimOpened: { icon: 'alert', tone: 'warn' },
  CommissionClaimDecided: { icon: 'check', tone: 'info' },
  AgentShareAboveEverest: { icon: 'alert', tone: 'warn' },
  AttendanceRequested: { icon: 'calendar', tone: 'info' },
  AttendanceDecided: { icon: 'check', tone: 'info' },
  PermissionsGranted: { icon: 'check', tone: 'ok' },
  PermissionsRevoked: { icon: 'alert', tone: 'warn' },
  DepartureOpened: { icon: 'alert', tone: 'warn' },
  DocumentArchived: { icon: 'file', tone: 'warn' },
  DocumentShared: { icon: 'file', tone: 'info' },
}

export function iconFor(kind: string) {
  return icons[kind] ?? { icon: 'bell' as IconName, tone: 'info' as const }
}

/** "قبل ساعة" / "an hour ago" / "1 saat önce". */
const justNow: Record<string, string> = { ar: 'هلأ', en: 'just now', tr: 'az önce' }

export function timeAgo(iso: string, lang: string, now = Date.now()): string {
  const seconds = Math.round((new Date(iso).getTime() - now) / 1000)
  if (Math.abs(seconds) < 60) return justNow[lang] ?? justNow.en
  const rtf = new Intl.RelativeTimeFormat(lang === 'ar' ? 'ar-SY-u-nu-latn' : lang === 'tr' ? 'tr' : 'en', { numeric: 'auto' })
  const steps: [Intl.RelativeTimeFormatUnit, number][] = [
    ['day', 86400],
    ['hour', 3600],
    ['minute', 60],
  ]
  for (const [unit, size] of steps) {
    if (Math.abs(seconds) >= size) return rtf.format(Math.round(seconds / size), unit)
  }
  return justNow[lang] ?? justNow.en
}
