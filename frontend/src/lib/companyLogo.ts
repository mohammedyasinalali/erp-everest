import { useQuery } from '@tanstack/react-query'
import { useEffect } from 'react'

export const COMPANY_LOGO_PATH = '/company/logo'
export const companyLogoKey = ['company', 'logo'] as const

/** The one object URL in use: every page shares it, so it is freed only when a new logo replaces it. */
let shownUrl: string | null = null

async function fetchCompanyLogo(signal: AbortSignal): Promise<string | null> {
  const response = await fetch(`/api${COMPANY_LOGO_PATH}`, { signal, credentials: 'same-origin' })
  const url = response.ok ? (URL.createObjectURL?.(await response.blob()) ?? null) : null
  if (shownUrl) URL.revokeObjectURL?.(shownUrl)
  shownUrl = url
  return url
}

/**
 * The logo management uploaded from the settings page, as a URL for an <img>, or null for none. Fetched once and
 * kept: saving a new one refreshes it (see the settings page).
 */
export function useCompanyLogo() {
  const logo = useQuery({
    queryKey: companyLogoKey,
    queryFn: ({ signal }) => fetchCompanyLogo(signal),
    staleTime: Infinity,
    retry: false,
  })
  return logo.data ?? null
}

/** Puts the company's logo on the browser tab, and back to the built-in icon when it's removed. */
export function useCompanyFavicon() {
  const url = useCompanyLogo()
  useEffect(() => {
    const link = document.querySelector<HTMLLinkElement>('link[rel="icon"]')
    if (!link) return
    link.type = url ? '' : 'image/svg+xml'
    link.href = url ?? '/favicon.svg'
  }, [url])
}
