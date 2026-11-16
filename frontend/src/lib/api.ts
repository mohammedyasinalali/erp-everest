/** Thin wrapper around fetch for calls to the Everest API (proxied to the backend in dev). */
export async function apiGet(path: string, init?: RequestInit): Promise<Response> {
  return fetch(`/api${path}`, { credentials: 'include', ...init })
}
