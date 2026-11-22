import { api } from './api'

export type LogoChange = { kind: 'keep' } | { kind: 'set'; file: File } | { kind: 'remove' }

export const LOGO_TYPES = ['image/png', 'image/jpeg', 'image/webp']
export const MAX_LOGO_BYTES = 1024 * 1024

/** Applies a logo change after the record itself was saved: upload, remove, or nothing. */
export async function saveLogo(path: string, change: LogoChange): Promise<void> {
  if (change.kind === 'set') {
    const form = new FormData()
    form.set('file', change.file)
    await api.put<void>(path, form)
  } else if (change.kind === 'remove') {
    await api.delete<void>(path)
  }
}
