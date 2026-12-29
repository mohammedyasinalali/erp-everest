/** Upload rules shared by every upload form; the API enforces the same ones. */
export const MAX_FILE_BYTES = 10 * 1024 * 1024
export const ACCEPTED_FILE_TYPES = 'application/pdf,image/jpeg,image/png,image/webp,image/heic'

/** Pictures every browser shows. */
export const PICTURE_TYPES = 'image/jpeg,image/png,image/webp'

export function isAcceptedFile(file: File, types = ACCEPTED_FILE_TYPES): boolean {
  return types.split(',').includes(file.type)
}

/** "PDF", "JPG", "PNG"… for the little badge next to a file. */
export function fileKind(contentType: string): string {
  if (contentType === 'application/pdf') return 'PDF'
  return contentType.replace('image/', '').toUpperCase().replace('JPEG', 'JPG')
}

export function formatSize(bytes: number): string {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}
