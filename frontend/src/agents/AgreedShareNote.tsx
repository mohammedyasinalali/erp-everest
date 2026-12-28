import { useTranslation } from 'react-i18next'
import { formatMoney } from '../lib/format'
import { useRateText } from './agreedShare'
import type { AgreedShare } from './types'

/** What the agent's own commission table gives for a registration, with a button that takes the amount. */
export default function AgreedShareNote({ agreed, onUse }: { agreed: AgreedShare | null | undefined; onUse?: () => void }) {
  const { t, i18n } = useTranslation()
  const text = useRateText()
  if (!agreed) return null
  const rule = text({ kind: agreed.kind, value: agreed.rate, currency: agreed.amount?.currency ?? null })
  return (
    <p className="muted agreed-share">
      {agreed.amount
        ? agreed.kind === 'Fixed'
          ? t('students.commission.agreedFixed', { money: formatMoney(agreed.amount, i18n.language) })
          : t('students.commission.agreed', { money: formatMoney(agreed.amount, i18n.language), rule })
        : t(`students.commission.agreedUnknown.${agreed.unknown ?? 'fee'}`, { rule })}
      {agreed.amount && onUse && (
        <>
          {' '}
          <button type="button" className="link-btn" onClick={onUse}>
            {t('students.commission.useAgreed')}
          </button>
        </>
      )}
    </p>
  )
}
