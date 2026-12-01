/**
 * wa.me link for a phone written with its country code ("+90 532…" or "0090 532…"); null when
 * the number has no country code (e.g. "0532…"), since WhatsApp needs the international form.
 */
export function whatsappHref(phone: string | null | undefined): string | null {
  const text = phone?.trim() ?? ''
  const international = text.startsWith('+') || text.startsWith('00')
  let digits = text.replace(/\D/g, '')
  if (text.startsWith('00')) digits = digits.slice(2)
  return international && digits.length >= 8 && digits.length <= 15 ? `https://wa.me/${digits}` : null
}

/** tel: link with the number as written, minus spaces and punctuation (a leading + is kept). */
export function telHref(phone: string | null | undefined): string | null {
  const text = phone?.trim() ?? ''
  const digits = text.replace(/\D/g, '')
  if (!digits) return null
  return `tel:${text.startsWith('+') ? '+' : ''}${digits}`
}
