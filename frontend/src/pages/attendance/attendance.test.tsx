import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AttendanceRow, EmployeeAttendance, MyAttendance, ScheduleRow, TeamAttendance } from '../../attendance/types'
import i18n from '../../i18n'
import { messageText } from '../../notifications/text'
import { json, mockApi, renderApp, staff, type Route } from '../../test/utils'

const slow = { timeout: 5000 }

const schedule: ScheduleRow = {
  id: 's1',
  effectiveFrom: '2026-12-01',
  days: [
    { day: 'Monday', startsAt: '09:00:00', endsAt: '18:00:00' },
    { day: 'Thursday', startsAt: '09:00:00', endsAt: '18:00:00' },
  ],
  breakMinutes: 60,
  setBy: 'ريم',
}

const day = (over: Partial<AttendanceRow>): AttendanceRow => ({
  day: '2026-12-10',
  state: 'Present',
  shift: { startsAt: '09:00:00', endsAt: '18:00:00' },
  leave: null,
  checkedInAt: '2026-12-10T09:25:00',
  checkedOutAt: null,
  breakStartedAt: null,
  breakMinutes: 0,
  workedMinutes: null,
  lateMinutes: 25,
  earlyMinutes: 0,
  overtimeMinutes: 0,
  missingCheckOut: false,
  enteredBy: null,
  note: null,
  requests: [],
  undecided: ['Late'],
  ...over,
})

const late = day({})
const absent = day({ day: '2026-12-07', state: 'Absent', checkedInAt: null, lateMinutes: 0, undecided: ['Absence'] })
const mine: MyAttendance = { fullName: 'سامر', today: '2026-12-10', step: 'Working', current: late, schedule, nextSchedule: null, days: [late, absent] }

type Call = { url: string; method: string; body: unknown }

function routes(calls: Call[], gets: Record<string, unknown>, answer: (url: string) => Response = () => new Response(null, { status: 204 })): Route[] {
  return [
    (url, method, init) => {
      if (method === 'GET' || url.includes('/auth/')) return undefined
      calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return answer(url)
    },
    (url) => {
      const hit = Object.keys(gets).find((k) => url.split('?')[0].endsWith(k))
      return hit ? json(gets[hit]) : undefined
    },
  ]
}

const click = (el: HTMLElement) => act(async () => fireEvent.click(el))

describe('Attendance (R09-01)', { timeout: 20000 }, () => {
  afterEach(() => vi.unstubAllGlobals())

  it('an employee checks out, takes a break, and explains being late', async () => {
    const calls: Call[] = []
    mockApi({ signedIn: staff, routes: routes(calls, { '/api/me/attendance': mine }) })
    await renderApp('/attendance')

    const today = await screen.findByRole('region', { name: 'أنت بالدوام' }, slow)
    expect(today).toHaveTextContent('حضرت 09:25')
    expect(screen.getByText(/ما بيأثر على الراتب/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'دوامي' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /دوام الموظفين/ })).not.toBeInTheDocument()
    expect(within(today).queryByRole('button', { name: 'تسجيل حضور' })).not.toBeInTheDocument()
    await click(within(today).getByRole('button', { name: 'بداية استراحة' }))
    await click(within(today).getByRole('button', { name: 'تسجيل انصراف' }))
    await waitFor(() => expect(calls.map((c) => c.url)).toEqual(['/api/me/attendance/break/start', '/api/me/attendance/check-out']))

    const month = screen.getByRole('region', { name: 'الشهر' })
    expect(month).toHaveTextContent('تأخير 25 دقيقة')
    await click(within(month).getByRole('button', { name: 'تبرير التأخير' }))
    const dialog = screen.getByRole('dialog', { name: 'تبرير التأخير' })
    const reason = within(dialog).getByRole('textbox', { name: 'السبب' })
    await click(within(dialog).getByRole('button', { name: 'إرسال' }))
    expect(reason).toHaveAccessibleDescription('هالحقل لازم.')
    fireEvent.change(reason, { target: { value: 'زحمة' } })
    await click(within(dialog).getByRole('button', { name: 'إرسال' }))
    await waitFor(() => expect(calls[2]).toEqual({ url: '/api/me/attendance/2026-12-10/excuse', method: 'POST', body: { matter: 'Late', excuse: 'زحمة' } }))
  })

  it('an employee asks to correct a day, and a refused time is said under its field', async () => {
    const calls: Call[] = []
    let refuse = true
    mockApi({
      signedIn: staff,
      routes: routes(calls, { '/api/me/attendance': mine }, () =>
        refuse ? json({ errors: { checkedOutAt: ['x'] } }, 400) : new Response(null, { status: 204 })),
    })
    await renderApp('/attendance')
    await click(await screen.findByRole('button', { name: 'تصحيح 7 كانون الأول' }, slow))
    const dialog = screen.getByRole('dialog', { name: 'طلب تصحيح الأوقات' })
    fireEvent.change(within(dialog).getByLabelText('الحضور'), { target: { value: '18:00' } })
    const out = within(dialog).getByLabelText('الانصراف')
    fireEvent.change(out, { target: { value: '01:30' } })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'السبب' }), { target: { value: 'دوام ليلي' } })
    await click(within(dialog).getByRole('button', { name: 'إرسال' }))
    await waitFor(() => expect(out).toHaveAccessibleDescription(/بعد الحضور/))
    // A check-out before the check-in is after midnight.
    expect(calls[0]).toEqual({
      url: '/api/me/attendance/2026-12-07/correction',
      method: 'POST',
      body: { checkedInAt: '2026-12-07T18:00:00', checkedOutAt: '2026-12-08T01:30:00', breakMinutes: 0, note: 'دوام ليلي' },
    })
    refuse = false
    await click(within(dialog).getByRole('button', { name: 'إرسال' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('tells an account with no employee record', async () => {
    mockApi({ signedIn: staff, routes: [(url) => (url.includes('/me/attendance') ? json({ code: 'no_employee_record' }, 404) : undefined)] })
    await renderApp('/attendance')
    expect(await screen.findByText(/مو مربوط بملف موظف/, undefined, slow)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'تسجيل حضور' })).not.toBeInTheDocument()
  })

  it('a manager accepts what was explained and refuses it with a reason', async () => {
    const calls: Call[] = []
    const asked = day({ requests: [{ id: 'r1', matter: 'Late', excuse: 'زحمة', checkedInAt: null, checkedOutAt: null, breakMinutes: null, status: 'Pending', decidedBy: null, decisionNote: null }] })
    const team: TeamAttendance = {
      today: '2026-12-10',
      members: [
        { id: 'e1', fullName: 'سامر', jobTitle: 'مستشار', department: 'Sales', hasSchedule: true, today: asked },
        { id: 'e2', fullName: 'لانا', jobTitle: 'مستشارة', department: 'Sales', hasSchedule: false, today: null },
      ],
      review: [
        { employeeId: 'e1', employee: 'سامر', day: asked },
        { employeeId: 'e1', employee: 'سامر', day: absent },
      ],
    }
    mockApi({
      signedIn: staff,
      routes: routes(calls, {
        '/api/attendance/team': team,
        '/api/nav/counts': { receiptsToReview: 0, studentsMissingReceipts: 0, leaveRequests: null, myTasks: 0, attendanceRequests: 1 },
      }),
    })
    await renderApp('/attendance/team')

    const review = await screen.findByRole('region', { name: 'بيستنى قرارك' }, slow)
    expect(review).toHaveTextContent('زحمة')
    expect(review).toHaveTextContent('ما كتب سبب.')
    expect(await screen.findByRole('link', { name: /دوام الموظفين/ })).toHaveTextContent('1')
    expect(within(screen.getByRole('region', { name: 'اليوم' })).getByRole('row', { name: /لانا/ })).toHaveTextContent('ما إله جدول دوام')

    await click(within(review).getByRole('button', { name: 'قبول · سامر · غياب' }))
    await waitFor(() => expect(calls[0]).toEqual({ url: '/api/attendance/employees/e1/days/2026-12-07/decide', method: 'POST', body: { matter: 'Absence', approve: true } }))
    await click(within(review).getByRole('button', { name: 'رفض · سامر · تأخير 25 دقيقة' }))
    const dialog = screen.getByRole('dialog', { name: 'رفض' })
    await click(within(dialog).getByRole('button', { name: 'رفض' }))
    expect(calls).toHaveLength(1)
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'السبب' }), { target: { value: 'كل يوم' } })
    await click(within(dialog).getByRole('button', { name: 'رفض' }))
    await waitFor(() => expect(calls[1].body).toEqual({ matter: 'Late', approve: false, note: 'كل يوم' }))
  })

  it('a manager changes the shifts from a date and enters times by hand', async () => {
    const calls: Call[] = []
    const employee: EmployeeAttendance = {
      id: 'e1', fullName: 'سامر', jobTitle: 'مستشار', department: 'Sales', today: '2026-12-10',
      schedules: [schedule, { ...schedule, id: 's0', effectiveFrom: '2026-11-01' }], days: [absent],
    }
    mockApi({ signedIn: staff, routes: routes(calls, { '/api/attendance/employees/e1': employee }, (url) => (url.endsWith('/schedules') ? json([]) : new Response(null, { status: 204 }))) })
    await renderApp('/attendance/employees/e1')

    await click(await screen.findByRole('button', { name: 'تغيير الدوام' }, slow))
    let dialog = screen.getByRole('dialog', { name: 'دوام سامر' })
    fireEvent.change(within(dialog).getByLabelText('من تاريخ'), { target: { value: '2026-12-15' } })
    fireEvent.change(within(dialog).getByLabelText('بداية الاثنين'), { target: { value: '10:00' } })
    await click(within(dialog).getByRole('checkbox', { name: 'الثلاثاء' }))
    await click(within(dialog).getByRole('checkbox', { name: 'الخميس' }))
    await click(within(dialog).getByRole('button', { name: 'حفظ' }))
    await waitFor(() =>
      expect(calls[0]).toEqual({
        url: '/api/attendance/employees/e1/schedules',
        method: 'POST',
        body: {
          effectiveFrom: '2026-12-15',
          breakMinutes: 60,
          days: [
            { day: 'Monday', startsAt: '10:00:00', endsAt: '18:00:00' },
            { day: 'Tuesday', startsAt: '10:00:00', endsAt: '18:00:00' },
          ],
        },
      }),
    )

    await click(screen.getByRole('button', { name: 'تعديل أوقات 7 كانون الأول' }))
    dialog = screen.getByRole('dialog', { name: 'تسجيل أوقات سامر' })
    fireEvent.change(within(dialog).getByLabelText('الانصراف'), { target: { value: '18:00' } })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'السبب' }), { target: { value: 'النت مقطوع' } })
    await click(within(dialog).getByRole('button', { name: 'حفظ' }))
    await waitFor(() =>
      expect(calls[1]).toMatchObject({ url: '/api/attendance/employees/e1/days/2026-12-07', method: 'PUT', body: { checkedInAt: '2026-12-07T09:00:00', checkedOutAt: '2026-12-07T18:00:00' } }),
    )
  })

  it("someone else's employee is not found", async () => {
    mockApi({ signedIn: staff, routes: [] })
    await renderApp('/attendance/employees/e9')
    expect(await screen.findByRole('heading', { name: i18n.t('common.notFound') }, slow)).toBeInTheDocument()
  })

  it('writes its notifications in the reader language', async () => {
    const say = (type: string, data: Record<string, string>) => messageText(i18n.getFixedT('ar'), type, data, 'ar')
    expect(say('AttendanceRequested', { employee: 'سامر', matter: 'Late', day: '2026-12-10' })).toBe('سامر بعت طلب بخصوص دوامه: تأخير (10 كانون الأول)')
    expect(say('AttendanceDecided', { matter: 'Late', day: '2026-12-10', decision: 'Rejected', note: '' })).toBe('تأخير يوم 10 كانون الأول: مرفوض')
  })
})
