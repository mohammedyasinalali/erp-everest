import { useTranslation } from 'react-i18next'
import { languages } from '../i18n'
import styles from './LanguageSwitcher.module.css'

export default function LanguageSwitcher() {
  const { t, i18n } = useTranslation()
  return (
    <div className={styles.seg} role="group" aria-label={t('common.language')}>
      {languages.map((lang) => (
        <button
          key={lang.code}
          type="button"
          aria-pressed={i18n.language === lang.code}
          onClick={() => void i18n.changeLanguage(lang.code)}
        >
          {lang.label}
        </button>
      ))}
    </div>
  )
}
