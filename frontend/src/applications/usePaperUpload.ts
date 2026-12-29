import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ApiError } from '../lib/api'
import { ACCEPTED_FILE_TYPES, isAcceptedFile, MAX_FILE_BYTES, PICTURE_TYPES } from '../lib/files'
import { useUploadStudentFile } from './api'
import type { StudentFileKind } from './types'

/** Sends one paper of a student's file the moment it is picked, and says what is wrong with it. */
export function usePaperUpload(base: string, kind: StudentFileKind) {
  const { t } = useTranslation()
  const upload = useUploadStudentFile(base)
  const [error, setError] = useState<string | null>(null)
  // The photo is shown on the student's page, so a PDF won't do.
  const accept = kind === 'Photo' ? PICTURE_TYPES : ACCEPTED_FILE_TYPES

  function send(file: File | undefined) {
    if (!file || upload.isPending) return
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file, accept)) return setError(kind === 'Photo' ? t('applications.photo.type') : t('upload.errors.type'))
    setError(null)
    upload.mutate(
      { kind, file },
      {
        onError: (err) => setError(err instanceof ApiError && err.status === 400 ? t('upload.errors.invalid') : t('upload.errors.network')),
      },
    )
  }

  return { accept, send, error, setError, pending: upload.isPending }
}
