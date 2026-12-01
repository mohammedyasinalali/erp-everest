import { useTranslation } from 'react-i18next'
import { telHref, whatsappHref } from '../lib/phone'
import Icon from './Icon'

/** WhatsApp and call links for someone's phone. Clicks don't reach a clickable table row around them. */
export default function ContactButtons({ phone, name }: { phone: string | null | undefined; name: string }) {
  const { t } = useTranslation()
  const whatsapp = whatsappHref(phone)
  const tel = telHref(phone)
  if (!whatsapp && !tel) return null
  return (
    <span className="contact-buttons" onClick={(e) => e.stopPropagation()}>
      {whatsapp && (
        <a className="contact whatsapp" href={whatsapp} target="_blank" rel="noreferrer" aria-label={t('contact.whatsapp', { name })} title={t('contact.whatsapp', { name })}>
          <Icon name="chat" size={17} />
        </a>
      )}
      {tel && (
        <a className="contact" href={tel} aria-label={t('contact.call', { name })} title={t('contact.call', { name })}>
          <Icon name="phone" size={17} />
        </a>
      )}
    </span>
  )
}
