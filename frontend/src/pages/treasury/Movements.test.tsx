import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import { beforeAll, describe, expect, it } from 'vitest'
import i18n from '../../i18n'
import type { MovementRow } from '../../treasury/types'
import Movements, { type MovementRights } from './Movements'

const row = (over: Partial<MovementRow>): MovementRow => ({
  id: 'm1',
  kind: 'Transfer',
  status: 'InTransit',
  fromId: 'safe',
  from: 'الخزنة الرئيسية',
  toId: 'custody',
  to: 'عهدة سارة',
  amount: 3000,
  currency: 'USD',
  toAmount: null,
  toCurrency: 'USD',
  usdRate: 1,
  usdEquivalent: 3000,
  operationOn: '2026-11-16',
  recordedAt: '2026-11-16T08:00:00Z',
  recordedBy: 'محمد',
  recordedById: 'mohammad',
  counterparty: null,
  actualRecipient: null,
  description: null,
  evidenceFileId: null,
  exceptionReason: null,
  needsEvidence: false,
  declineReason: null,
  reversalOfId: null,
  reversedById: null,
  ...over,
})

function show(rows: MovementRow[], rights: Partial<MovementRights>) {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <Movements rows={rows} rights={{ holds: [], me: 'me', supervise: false, record: true, ...rights }} empty="" />
    </QueryClientProvider>,
  )
}

describe('Movement buttons', () => {
  beforeAll(() => i18n.changeLanguage('ar'))

  it('lets only the receiver, a supervisor or whoever sent it refuse money in transit', () => {
    show([row({})], {})
    expect(screen.queryByRole('button', { name: 'ما وصلت / رفض' })).not.toBeInTheDocument()

    show([row({ id: 'm2', recordedById: 'me' })], {})
    expect(screen.getByRole('button', { name: 'ما وصلت / رفض' })).toBeInTheDocument()
  })

  it("never offers a supervisor to approve the money they put in themselves", () => {
    show([row({ kind: 'PersonalFunding', status: 'AwaitingApproval', recordedById: 'me', fromId: null, from: null })], { supervise: true })
    expect(screen.queryByRole('button', { name: 'موافقة' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'ما وصلت / رفض' })).toBeInTheDocument()
  })

  it('offers it for someone else to approve', () => {
    show([row({ kind: 'PersonalFunding', status: 'AwaitingApproval', fromId: null, from: null })], { supervise: true })
    expect(screen.getByRole('button', { name: 'موافقة' })).toBeInTheDocument()
  })
})
