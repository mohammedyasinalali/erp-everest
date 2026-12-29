import { useTranslation } from 'react-i18next'
import { formatMoney, formatMonth, type Currency } from '../../lib/format'
import type { ContractRow, ShareCalculation } from '../../payroll/types'

/** A contract's drawing, share and guarantee, apart from its salary (R09-03). Nothing for a contract without a share. */
export function ShareTerms({ contract: c }: { contract: ContractRow }) {
  const { t, i18n } = useTranslation()
  if (c.sharePercent === null) return null
  const money = (amount: number) => formatMoney({ amount, currency: c.currency }, i18n.language)
  return (
    <div>
      <small className="muted">
        {[
          t('payroll.share.terms', { percent: c.sharePercent, basis: c.shareBasis }),
          c.monthlyDrawing > 0 && t('payroll.share.drawing', { money: money(c.monthlyDrawing) }),
          c.guarantee !== null && t('payroll.share.guarantee', { money: money(c.guarantee) }),
        ]
          .filter(Boolean)
          .join(' · ')}
      </small>
    </div>
  )
}

/** How a share was worked out, so whoever approves it can check it. */
export function ShareWorking({ calculation: c, currency }: { calculation: ShareCalculation; currency: Currency }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const money = (amount: number) => formatMoney({ amount, currency }, lang)
  const month = (iso: string) => {
    const [y, m] = iso.split('-').map(Number)
    return formatMonth(y, m, lang)
  }
  return (
    <div>
      <small className="muted">
        {[
          c.from === c.to ? month(c.from) : `${month(c.from)} – ${month(c.to)}`,
          t('payroll.share.working', { percent: c.percent, profit: money(c.profit), share: money(c.share) }),
          c.guarantee !== null && c.guarantee > c.share && t('payroll.share.guaranteed', { money: money(c.guarantee) }),
          c.drawn > 0 && t('payroll.share.drawn', { money: money(c.drawn) }),
        ]
          .filter(Boolean)
          .join(' · ')}
      </small>
    </div>
  )
}
