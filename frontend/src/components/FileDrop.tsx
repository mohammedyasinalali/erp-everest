import { useId, useState, type DragEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { ACCEPTED_FILE_TYPES, formatSize } from '../lib/files'
import styles from './FileDrop.module.css'

/** "Choose a file or drag it here" box, as in the upload dialog mockup. */
export default function FileDrop({ file, onChange }: { file: File | null; onChange: (file: File | null) => void }) {
  const { t } = useTranslation()
  const id = useId()
  const [over, setOver] = useState(false)

  function onDrop(e: DragEvent) {
    e.preventDefault()
    setOver(false)
    const dropped = e.dataTransfer.files?.[0]
    if (dropped) onChange(dropped)
  }

  return (
    <div
      className={`${styles.drop} ${over ? styles.over : ''}`}
      onDragOver={(e) => {
        e.preventDefault()
        setOver(true)
      }}
      onDragLeave={() => setOver(false)}
      onDrop={onDrop}
    >
      <input
        id={id}
        className="sr-only"
        type="file"
        accept={ACCEPTED_FILE_TYPES}
        onChange={(e) => onChange(e.target.files?.[0] ?? null)}
      />
      {file ? (
        <p>
          <b dir="ltr">{file.name}</b> · {formatSize(file.size)}{' '}
          <label htmlFor={id} className={styles.pick}>
            {t('upload.change')}
          </label>
        </p>
      ) : (
        <p>
          <span className={styles.icon} aria-hidden="true">
            ⇪
          </span>
          <label htmlFor={id} className={styles.pick}>
            {t('upload.choose')}
          </label>{' '}
          {t('upload.orDrag')}
        </p>
      )}
      <small>{t('upload.hint')}</small>
    </div>
  )
}
