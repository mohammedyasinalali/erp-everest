import { describe, expect, it } from 'vitest'
import i18n from '../i18n'
import { messageText } from './text'

const request = { employee: 'سارة', type: 'Annual', days: '5', from: '2026-11-23', to: '2026-11-27' }

describe('leave request messages', () => {
  it('warn when the request goes past the annual allowance', () => {
    expect(messageText(i18n.getFixedT('ar'), 'LeaveRequested', { ...request, overBy: '2' }, 'ar')).toContain('بيتجاوز الرصيد بيومين')
    expect(messageText(i18n.getFixedT('en'), 'LeaveRequest', { ...request, overBy: '3' }, 'en')).toContain('3 days over the allowance')
    expect(messageText(i18n.getFixedT('tr'), 'LeaveRequest', { ...request, overBy: '1' }, 'tr')).toContain('1 gün aşıyor')
  })

  it('say nothing extra when it fits', () => {
    const text = messageText(i18n.getFixedT('en'), 'LeaveRequested', request, 'en')
    expect(text).not.toContain('allowance')
  })
})
