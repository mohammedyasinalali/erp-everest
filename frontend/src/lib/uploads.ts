import type { TFunction } from 'i18next'
import type { FormProblem } from '../components/Form'
import { ApiError } from './api'
import { isAcceptedFile, MAX_FILE_BYTES } from './files'
import { refused } from './refusal'

/** What is wrong with the file a form is about to send. */
export function fileProblem(file: File | null, t: TFunction): string | false {
  if (!file) return t('form.needsFile')
  if (file.size > MAX_FILE_BYTES) return t('upload.errors.tooBig')
  return !isAcceptedFile(file) && t('upload.errors.type')
}

/** What to show when a form with a file wasn't accepted. */
export function uploadRefused(err: unknown, t: TFunction, known: Record<string, string> = {}): FormProblem {
  if (!(err instanceof ApiError) || err.status !== 400) return { text: t('upload.errors.network') }
  return refused(err, t, { file: t('documents.badFile'), ...known })
}
