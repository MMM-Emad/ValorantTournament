// The server cap for ticket/chat screenshots. Checked before upload so
// a 6MB phone photo fails here with a clear message instead of after a
// full upload to a generic request-size refusal.
export const MAX_IMAGE_BYTES = 5 * 1024 * 1024

export function imageSizeError(file: File | null): string | null {
  if (!file || file.size <= MAX_IMAGE_BYTES) return null
  return `That screenshot is ${(file.size / (1024 * 1024)).toFixed(1)} MB. The limit is 5 MB — crop or compress it and try again.`
}
