import { createBrowserRouter } from 'react-router'
import AppLayout from './layouts/AppLayout'
import HomePage from './pages/HomePage'
import NotFoundPage from './pages/NotFoundPage'
import PlaceholderPage from './pages/PlaceholderPage'

export const routes = [
  {
    element: <AppLayout />,
    children: [
      { index: true, element: <HomePage /> },
      { path: 'tasks', element: <PlaceholderPage titleKey="nav.tasks" /> },
      { path: 'agents', element: <PlaceholderPage titleKey="nav.agents" /> },
      { path: 'employees', element: <PlaceholderPage titleKey="nav.employees" /> },
      { path: 'documents', element: <PlaceholderPage titleKey="nav.documents" /> },
      { path: 'settings', element: <PlaceholderPage titleKey="nav.settings" /> },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
]

export const router = createBrowserRouter(routes)
