import { useTranslation } from 'react-i18next'
import { formatMoney } from '../lib/format'
import type { AgentRate, AgreedShare } from './types'

/** A line's commission in words: "$500", "40% of Everest's commission". */
export function useRateText() {
  const { t, i18n } = useTranslation()
  return (rate: Pick<AgentRate, 'kind' | 'value' | 'currency'>) =>
    rate.kind === 'Fixed'
      ? formatMoney({ amount: rate.value, currency: rate.currency ?? 'USD' }, i18n.language)
      : t(`agents.rates.value.${rate.kind}`, { percent: rate.value })
}

/** The amount typed isn't what the table gives. */
export function differsFromAgreed(agreed: AgreedShare | null | undefined, amount: number | null, currency: string): boolean {
  return !!agreed?.amount && amount !== null && (agreed.amount.amount !== amount || agreed.amount.currency !== currency)
}
