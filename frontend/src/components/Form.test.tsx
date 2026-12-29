import { act, fireEvent, render, screen } from '@testing-library/react'
import { useState } from 'react'
import { beforeAll, describe, expect, it, vi } from 'vitest'
import i18n from '../i18n'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'
import Form, { type FormProblem } from './Form'

/** By accessible name: the message inside a label isn't part of it. */
const field = (name: string) => screen.getByRole('textbox', { name })
const from = () => document.querySelector('[name="from"]')!
const click = (name: string) => act(async () => fireEvent.click(screen.getByRole('button', { name })))

function Sample({ onSubmit, problem }: { onSubmit: () => void; problem?: FormProblem }) {
  const [amount, setAmount] = useState('')
  const [reason, setReason] = useState(true)
  return (
    <Form onSubmit={onSubmit} problem={problem} check={() => ({ amount: !(Number(amount) > 0) && 'Above zero.' })}>
      <label className="field">
        <span>Name</span>
        <input name="name" required aria-describedby="hint" />
      </label>
      <label className="field">
        <span>Amount</span>
        <input name="amount" value={amount} onChange={(e) => setAmount(e.target.value)} />
      </label>
      {reason && (
        <label className="field">
          <span>Reason</span>
          <input name="reason" required />
        </label>
      )}
      <fieldset className="field">
        <legend>Side</legend>
        <label>
          <input type="radio" name="side" required /> Left
        </label>
        <label>
          <input type="radio" name="side" required /> Right
        </label>
      </fieldset>
      <label className="field">
        <span>From</span>
        <input type="date" name="from" min="2026-12-21" defaultValue="2026-12-01" />
      </label>
      <button type="button" onClick={() => setAmount('7')}>
        Suggest
      </button>
      <button type="button" onClick={() => setReason(false)}>
        No reason
      </button>
      <button>Save</button>
    </Form>
  )
}

describe('Form', () => {
  beforeAll(() => i18n.changeLanguage('en'))

  it('says under each field what is wrong, all at once, and goes to the first', async () => {
    const onSubmit = vi.fn()
    render(<Sample onSubmit={onSubmit} />)
    fireEvent.change(field('Name'), { target: { value: '   ' } })
    await click('Save')

    expect(onSubmit).not.toHaveBeenCalled()
    expect(field('Name')).toHaveAccessibleDescription('This field is required.')
    expect(field('Name')).toHaveFocus()
    expect(field('Amount')).toHaveAccessibleDescription('Above zero.')
    expect(screen.getAllByText('Choose an option.')).toHaveLength(1)
    expect(from()).toHaveAccessibleDescription(/It must be .*2026 or later/)
    expect(screen.getByRole('alert')).toHaveTextContent('Correct these fields: Name, Amount, Reason, Side, From.')
  })

  it('takes a message away when its field is corrected or leaves the form', async () => {
    const onSubmit = vi.fn()
    render(<Sample onSubmit={onSubmit} />)
    await click('Save')

    fireEvent.change(field('Name'), { target: { value: 'Ali' } })
    expect(field('Name')).toBeValid()
    expect(field('Name')).toHaveAttribute('aria-describedby', 'hint')
    await click('No reason')
    fireEvent.click(screen.getByLabelText('Right'))
    expect(screen.getByRole('alert')).toHaveTextContent('Correct these fields: Amount, From.')

    fireEvent.change(field('Amount'), { target: { value: '5' } })
    fireEvent.change(from(), { target: { value: '2026-12-22' } })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    await click('Save')
    expect(onSubmit).toHaveBeenCalledOnce()
  })

  it('takes a message away when the page fills the field in by itself', async () => {
    render(<Sample onSubmit={vi.fn()} />)
    await click('Save')
    expect(field('Amount')).toBeInvalid()
    await click('Suggest')
    expect(field('Amount')).toBeValid()
    expect(field('Name')).toBeInvalid()
  })

  it('marks what the server refused, and says the rest in the alert', async () => {
    const t = i18n.getFixedT('en')
    const err = new ApiError(400, undefined, 'Invalid', { Name: ['English text'], Amount: ['?'], grant: ['?'] })
    render(<Sample onSubmit={vi.fn()} problem={refused(err, t, { name: 'Taken.' })} />)

    expect(field('Name')).toHaveAccessibleDescription('Taken.')
    expect(field('Amount')).toHaveAccessibleDescription('This value is not accepted.')
    expect(screen.getByRole('alert')).toHaveTextContent('These details were not accepted. Check them and try again. Correct these fields: Name, Amount.')
    expect(refused(new Error('offline'), t)).toEqual({ text: t('common.saveError') })
  })
})
