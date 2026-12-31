// The server cap for ticket/chat screenshots. Checked before upload so
// a 6MB phone photo fails here with a clear message instead of after a
// full upload to a generic request-size refusal.
export const MAX_IMAGE_BYTES = 5 * 1024 * 1024

export function imageSizeError(file: File | null): string | null {
  if (!file || file.size <= MAX_IMAGE_BYTES) return null
  return `That screenshot is ${(file.size / (1024 * 1024)).toFixed(1)} MB. The limit is 5 MB — crop or compress it and try again.`
}

// Screenshots arrive as 1080p PNGs of 2-5 MB. Cloudinary's free tier
// meters storage+bandwidth in credits, so a 300-team tournament of raw
// PNGs can exhaust a month of quota mid-event. Re-encode in the browser
// (no transformation credits): cap the long edge at 1920px and encode
// WebP, falling back to JPEG, at a quality that keeps scoreboard text
// readable. Anything already small, undecodable, or that would grow is
// uploaded untouched.
const MAX_EDGE = 1920
const SKIP_BELOW_BYTES = 300 * 1024

export async function compressImage(file: File): Promise<File> {
  if (!file.type.startsWith('image/') || file.size <= SKIP_BELOW_BYTES) return file
  try {
    const bitmap = await createImageBitmap(file)
    const scale = Math.min(1, MAX_EDGE / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    const context = canvas.getContext('2d')
    if (!context) return file
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    bitmap.close()
    for (const [type, extension] of [
      ['image/webp', 'webp'],
      ['image/jpeg', 'jpg'],
    ] as const) {
      const blob = await new Promise<Blob | null>((resolve) =>
        canvas.toBlob(resolve, type, 0.82),
      )
      if (blob && blob.type === type && blob.size < file.size) {
        const name = file.name.replace(/\.[^.]+$/, '') + '.' + extension
        return new File([blob], name, { type })
      }
    }
    return file
  } catch {
    return file
  }
}
