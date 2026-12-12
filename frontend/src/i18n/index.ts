import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import ar from './locales/ar.json'
import en from './locales/en.json'
import tr from './locales/tr.json'

export const languages = [
  { code: 'ar', label: 'عربي', dir: 'rtl' },
  { code: 'en', label: 'English', dir: 'ltr' },
  { code: 'tr', label: 'Türkçe', dir: 'ltr' },
] as const

export type LanguageCode = (typeof languages)[number]['code']

const STORAGE_KEY = 'everest.lang'
const DEFAULT_LANGUAGE: LanguageCode = 'ar'

function isLanguage(value: unknown): value is LanguageCode {
  return languages.some((l) => l.code === value)
}

function readStoredLanguage(): LanguageCode {
  try {
    const stored = localStorage.getItem(STORAGE_KEY)
    return isLanguage(stored) ? stored : DEFAULT_LANGUAGE
  } catch {
    return DEFAULT_LANGUAGE
  }
}

/** Keep <html lang/dir> in sync so the whole layout flips between RTL and LTR. */
function applyDocumentLanguage(lng: string) {
  const lang = languages.find((l) => l.code === lng) ?? languages[0]
  document.documentElement.lang = lang.code
  document.documentElement.dir = lang.dir
  try {
    localStorage.setItem(STORAGE_KEY, lang.code)
  } catch {
    // Storage may be unavailable (private mode); the language still applies for this visit.
  }
}

i18n.on('languageChanged', applyDocumentLanguage)

void i18n.use(initReactI18next).init({
  resources: {
    ar: { translation: ar },
    en: { translation: en },
    tr: { translation: tr },
  },
  lng: readStoredLanguage(),
  fallbackLng: DEFAULT_LANGUAGE,
  interpolation: { escapeValue: false },
})

applyDocumentLanguage(i18n.language)

/** Switch to a signed-in user's preferred language, if it's one the app has and isn't already showing. */
export function applyPreferredLanguage(preferred: string | null | undefined) {
  if (isLanguage(preferred) && i18n.language !== preferred) void i18n.changeLanguage(preferred)
}

export default i18n
