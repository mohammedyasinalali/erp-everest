import { createBrowserRouter, type RouteObject } from 'react-router'
import RequireRole from './auth/RequireRole'
import AppLayout from './layouts/AppLayout'
import PortalLayout from './layouts/PortalLayout'
import HomePage from './pages/HomePage'
import LoginPage from './pages/LoginPage'
import NotFoundPage from './pages/NotFoundPage'
import PlaceholderPage from './pages/PlaceholderPage'
import PortalHomePage from './pages/portal/PortalHomePage'
import AgentProfilePage from './pages/agents/AgentProfilePage'
import AgentsPage from './pages/agents/AgentsPage'

export const routes: RouteObject[] = [
  { path: '/login', element: <LoginPage /> },
  {
    element: <RequireRole roles={['Admin', 'Staff']} />,
    children: [
      {
        element: <AppLayout />,
        children: [
          { index: true, element: <HomePage /> },
          { path: 'tasks', element: <PlaceholderPage titleKey="nav.tasks" /> },
          { path: 'agents', element: <AgentsPage /> },
          { path: 'agents/:id', element: <AgentProfilePage /> },
          { path: 'employees', element: <PlaceholderPage titleKey="nav.employees" /> },
          { path: 'documents', element: <PlaceholderPage titleKey="nav.documents" /> },
          { path: 'settings', element: <PlaceholderPage titleKey="nav.settings" /> },
          {
            element: <RequireRole roles={['Admin']} />,
            children: [{ path: 'users', element: <PlaceholderPage titleKey="nav.users" /> }],
          },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
  {
    path: '/portal',
    element: <RequireRole roles={['Agent']} />,
    children: [
      {
        element: <PortalLayout />,
        children: [
          { index: true, element: <PortalHomePage /> },
          { path: 'installments', element: <PlaceholderPage titleKey="portal.nav.installments" /> },
          { path: 'documents', element: <PlaceholderPage titleKey="portal.nav.documents" /> },
          { path: 'commissions', element: <PlaceholderPage titleKey="portal.nav.commissions" /> },
          { path: 'report', element: <PlaceholderPage titleKey="portal.nav.report" /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]

export const router = createBrowserRouter(routes)
