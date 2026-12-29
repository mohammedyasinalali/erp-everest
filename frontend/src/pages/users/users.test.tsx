import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { passwordProblems, generatePassword } from '../../lib/password'
import { admin, json, mockApi, renderApp, staff, type Route } from '../../test/utils'
import type { UserRow } from '../../users/api'

const arab = { id: 'arab', nameAr: 'السوق العربي', nameEn: 'Arab market', nameTr: 'Arap pazarı' }
const turkmen = { id: 'turkmen', nameAr: 'السوق التركماني', nameEn: 'Turkmen market', nameTr: 'Türkmen pazarı' }
const founder = { id: 'founder', nameAr: 'محفظة المؤسس', nameEn: "Founder's portfolio", nameTr: 'Kurucu portföyü' }
const market = (of: typeof arab, isFounder = false) => ({ ...of, isActive: true, isFounder, canAddAgents: true, agents: 1, employees: 1 })

const base: Omit<UserRow, 'id' | 'fullName' | 'email' | 'role'> = {
  agentId: null,
  agentName: null,
  isActive: true,
  lockedUntil: null,
  mustChangePassword: false,
  preferredLanguage: 'ar',
  createdAt: '2026-11-01T10:00:00Z',
  lastSignInAt: '2026-11-17T10:00:00Z',
  position: null,
  twoFactorEnabled: false,
  markets: null,
}

const users: UserRow[] = [
  { ...base, id: admin.id, fullName: 'محمد', email: 'admin@everest.local', role: 'Admin', position: 'Ceo' },
  {
    ...base,
    id: 's1',
    fullName: 'سارة',
    email: 'sara@everest.local',
    role: 'Staff',
    position: 'AdmissionsOfficer',
    markets: [arab],
    lockedUntil: '2026-11-18T12:00:00Z',
  },
  {
    ...base,
    id: 'a1',
    fullName: 'أحمد العلي',
    email: 'ahmad@agent.local',
    role: 'Agent',
    agentId: 'ag1',
    agentName: 'أحمد العلي',
    mustChangePassword: true,
    lastSignInAt: null,
  },
  { ...base, id: 'x1', fullName: 'خالد', email: 'khaled@everest.local', role: 'Staff', isActive: false },
]

type Post = { url: string; body: Record<string, unknown> | undefined }

function routes(posts: Post[]): Route[] {
  return [
    (url, method, init) => {
      if (method === 'POST' || method === 'PUT') {
        if (url.includes('/auth/')) return undefined
        posts.push({ url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
        if (url.endsWith('/api/users') && method === 'POST') return json(users[1], 201)
        return url.includes('reset-password') || url.match(/(activate|deactivate|unlock)$/)
          ? new Response(null, { status: 204 })
          : json(users[1])
      }
      return undefined
    },
    (url) =>
      url.endsWith('/users/available-agents')
        ? json([
            { id: 'ag2', fullName: 'رامي حداد', city: 'غازي عنتاب', status: 'Active', logins: 0 },
            { id: 'ag3', fullName: 'نور الخطيب', city: 'عمّان', status: 'Active', logins: 2 },
          ])
        : undefined,
    (url) => (url.endsWith('/api/users') ? json(users) : undefined),
    (url) => (url.endsWith('/api/markets') ? json([market(arab), market(turkmen), market(founder, true)]) : undefined),
  ]
}

const row = async (name: string) => (await screen.findByText(name)).closest('tr')!

describe('Users page', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists accounts with position, linked agent and status', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/users')

    const sara = await row('سارة')
    expect(within(sara).getByText('موظف قبول وتسجيل')).toBeInTheDocument()
    expect(within(sara).getByText('مقفول مؤقتاً')).toBeInTheDocument()
    expect(within(sara).getByRole('button', { name: 'فك القفل' })).toBeInTheDocument()

    const ahmad = (await screen.findByText('ahmad@agent.local')).closest('tr')!
    expect(within(ahmad).getByText('وكيل')).toBeInTheDocument()
    expect(within(ahmad).getByText('لازم يغيّر كلمة السر')).toBeInTheDocument()
    expect(within(ahmad).getByText('ما دخل لسا')).toBeInTheDocument()

    expect(within(await row('خالد')).getByRole('button', { name: 'تفعيل' })).toBeInTheDocument()

    // Your own row can't be reset or deactivated from here.
    const me = (await screen.findByText('admin@everest.local')).closest('tr')!
    expect(within(me).getByText('(أنت)')).toBeInTheDocument()
    expect(within(me).queryByRole('button', { name: 'تعطيل' })).not.toBeInTheDocument()
    expect(within(me).queryByRole('button', { name: 'كلمة سر جديدة' })).not.toBeInTheDocument()
  })

  it('filters by role, status and search', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/users')
    await screen.findByText('سارة')

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'الوكلاء' })))
    expect(screen.queryByText('سارة')).not.toBeInTheDocument()
    expect(screen.getByText('ahmad@agent.local')).toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'معطّلين' })))
    expect(screen.getByText('خالد')).toBeInTheDocument()
    expect(screen.queryByText('ahmad@agent.local')).not.toBeInTheDocument()

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'الكل' })))
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'SARA@' } })
    expect(screen.getByText('سارة')).toBeInTheDocument()
    expect(screen.queryByText('خالد')).not.toBeInTheDocument()
  })

  it('creates a staff account and shows the temporary password once', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/users')
    const add = await screen.findByRole('button', { name: '+ أضف مستخدم' })
    await act(async () => fireEvent.click(add))

    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('الاسم الكامل'), { target: { value: 'ليلى' } })
    fireEvent.change(within(dialog).getByLabelText('الإيميل'), { target: { value: 'layla@everest.local' } })
    const password = (within(dialog).getByLabelText('كلمة سر مؤقتة') as HTMLInputElement).value
    expect(passwordProblems(password)).toEqual([])

    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إنشاء الحساب' })))
    expect(posts).toContainEqual({
      url: '/api/users',
      body: {
        fullName: 'ليلى',
        email: 'layla@everest.local',
        password,
        position: 'Employee',
        agentId: null,
        preferredLanguage: 'ar',
        marketIds: [],
      },
    })
    expect(await screen.findByText('الحساب جاهز')).toBeInTheDocument()
    expect(screen.getByTestId('temp-password')).toHaveTextContent(password)
  })

  it("sets an employee's markets, and a market manager needs one", async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/users')
    const sara = await row('سارة')
    expect(within(sara).getByText('السوق العربي')).toBeInTheDocument()
    await act(async () => fireEvent.click(within(sara).getByRole('button', { name: 'تعديل' })))

    const dialog = await screen.findByRole('dialog')
    const box = (name: string) => within(dialog).queryByRole('checkbox', { name }) as HTMLInputElement
    const save = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'حفظ' })))
    await within(dialog).findByRole('checkbox', { name: 'السوق التركماني' })
    expect(box('السوق العربي')).toBeChecked()
    expect(box('محفظة المؤسس')).not.toBeChecked()

    // The founder's book isn't a market manager's, and they work with one market at least.
    const position = within(dialog).getByLabelText('المنصب')
    fireEvent.change(position, { target: { value: 'MarketManager' } })
    expect(box('محفظة المؤسس')).toBeNull()
    fireEvent.click(box('السوق العربي'))
    await save()
    expect(within(dialog).getByText('اختار سوق واحد على الأقل لمدير السوق.')).toBeInTheDocument()
    expect(posts).toHaveLength(0)

    fireEvent.click(box('السوق التركماني'))
    await save()
    expect(posts[0]).toMatchObject({ url: '/api/users/s1', body: { position: 'MarketManager', marketIds: ['turkmen'] } })

    // Management isn't limited by market.
    fireEvent.change(position, { target: { value: 'Deputy' } })
    expect(within(dialog).queryAllByRole('checkbox')).toHaveLength(0)
  })

  it('says under each field what is wrong with a new account', async () => {
    const posts: Post[] = []
    const taken: Route = (url, method) => (url.endsWith('/api/users') && method === 'POST' ? json({ errors: { email: ['Taken'] } }, 400) : undefined)
    mockApi({ signedIn: admin, routes: [taken, ...routes(posts)] })
    await renderApp('/users')
    const add = await screen.findByRole('button', { name: '+ أضف مستخدم' })
    await act(async () => fireEvent.click(add))
    const dialog = await screen.findByRole('dialog')
    const field = (name: string) => dialog.querySelector(`[name="${name}"]`)!
    const create = () => act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إنشاء الحساب' })))

    fireEvent.change(field('position'), { target: { value: 'Agent' } })
    fireEvent.change(field('email'), { target: { value: 'layla' } })
    fireEvent.change(field('password'), { target: { value: 'onlyletters' } })
    await create()
    expect(field('agentId')).toHaveAccessibleDescription('اختار من الخيارات.')
    expect(field('fullName')).toHaveAccessibleDescription('هالحقل لازم.')
    expect(field('email')).toHaveAccessibleDescription(/الإيميل مو صحيح/)
    expect(field('password')).toHaveAccessibleDescription('10 أحرف على الأقل، فيها حرف إنجليزي صغير ورقم.')

    fireEvent.change(field('position'), { target: { value: 'Employee' } })
    fireEvent.change(field('fullName'), { target: { value: 'ليلى' } })
    fireEvent.change(field('email'), { target: { value: 'layla@everest.local' } })
    fireEvent.change(field('password'), { target: { value: 'letters-and-1' } })
    await create()
    expect(field('email')).toHaveAccessibleDescription(/مستخدم بحساب تاني/)
    expect(field('fullName')).toBeValid()
  })

  it('creates an agent account from the agent picker, taking the agent name', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/users')
    const add = await screen.findByRole('button', { name: '+ أضف مستخدم' })
    await act(async () => fireEvent.click(add))
    const dialog = await screen.findByRole('dialog')

    fireEvent.change(within(dialog).getByLabelText('المنصب'), { target: { value: 'Agent' } })
    const picker = await within(dialog).findByLabelText('الوكيل')
    await within(picker).findByText(/رامي حداد/)
    fireEvent.change(picker, { target: { value: 'ag2' } })
    expect(within(dialog).getByLabelText('الاسم الكامل')).toHaveValue('رامي حداد')

    fireEvent.change(within(dialog).getByLabelText('الإيميل'), { target: { value: 'rami@agent.local' } })
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'إنشاء الحساب' })))
    expect(posts[0].body).toMatchObject({ role: 'Agent', agentId: 'ag2', fullName: 'رامي حداد' })
  })

  it("leaves the name to type for another of the agent's staff", async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/users?newAgent=ag3')
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText(/عنده حسابين/)).toBeInTheDocument()
    expect(within(dialog).getByLabelText('الاسم الكامل')).toHaveValue('')
  })

  it('opens ready to create a login for the agent chosen on their profile', async () => {
    mockApi({ signedIn: admin, routes: routes([]) })
    await renderApp('/users?newAgent=ag2')
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByLabelText('المنصب')).toHaveValue('Agent')
    expect(await within(dialog).findByDisplayValue('رامي حداد')).toBeInTheDocument()
    expect(within(dialog).getByLabelText('الوكيل')).toHaveValue('ag2')
  })

  it('resets a password and shows the new temporary one', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/users')
    const resetButton = within(await row('سارة')).getByRole('button', { name: 'كلمة سر جديدة' })
    await act(async () => fireEvent.click(resetButton))
    const dialog = await screen.findByRole('dialog')
    const password = (within(dialog).getByLabelText('كلمة سر مؤقتة') as HTMLInputElement).value

    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'كلمة سر جديدة' })))
    expect(posts).toContainEqual({ url: '/api/users/s1/reset-password', body: { newPassword: password } })
    expect(await screen.findByTestId('temp-password')).toHaveTextContent(password)
  })

  it('deactivates only after confirming, and unlocks directly', async () => {
    const posts: Post[] = []
    mockApi({ signedIn: admin, routes: routes(posts) })
    await renderApp('/users')
    const sara = await row('سارة')

    await act(async () => fireEvent.click(within(sara).getByRole('button', { name: 'فك القفل' })))
    expect(posts.map((p) => p.url)).toContain('/api/users/s1/unlock')

    await act(async () => fireEvent.click(within(sara).getByRole('button', { name: 'تعطيل' })))
    expect(posts.map((p) => p.url)).not.toContain('/api/users/s1/deactivate')
    const dialog = await screen.findByRole('dialog')
    await act(async () => fireEvent.click(within(dialog).getByRole('button', { name: 'تعطيل' })))
    expect(posts.map((p) => p.url)).toContain('/api/users/s1/deactivate')
  })

  it('is for admins only', async () => {
    mockApi({ signedIn: staff, routes: routes([]) })
    const { router } = await renderApp('/users')
    await screen.findByRole('link', { name: 'الوكلاء' })
    expect(router.state.location.pathname).toBe('/')
  })
})

describe('Temporary passwords', () => {
  it('always meet the server rules and differ each time', () => {
    const seen = new Set<string>()
    for (let i = 0; i < 200; i++) {
      const p = generatePassword()
      expect(passwordProblems(p)).toEqual([])
      expect(p).not.toMatch(/[01lo]/)
      seen.add(p)
    }
    expect(seen.size).toBe(200)
  })
})
