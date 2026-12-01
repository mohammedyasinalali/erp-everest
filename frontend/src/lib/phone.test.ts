import { describe, expect, it } from 'vitest'
import { telHref, whatsappHref } from './phone'

describe('phone links', () => {
  it('opens WhatsApp only for international numbers', () => {
    expect(whatsappHref('+90 532 000 12 34')).toBe('https://wa.me/905320001234')
    expect(whatsappHref('00962 79 000 0000')).toBe('https://wa.me/962790000000')
    expect(whatsappHref('+964 (770) 000-0000')).toBe('https://wa.me/9647700000000')
    // No country code: we can't know the country.
    expect(whatsappHref('0532 000 12 34')).toBeNull()
    expect(whatsappHref('+90')).toBeNull()
    expect(whatsappHref(null)).toBeNull()
  })

  it('calls the number as written, without spaces', () => {
    expect(telHref('+90 532 000 12 34')).toBe('tel:+905320001234')
    expect(telHref('0532-000-12-34')).toBe('tel:05320001234')
    expect(telHref('  ')).toBeNull()
  })
})
