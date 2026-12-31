// Pre-compression ceiling for ticket/chat screenshots: the original
// may be up to 5 MB because compressImage below shrinks it to ~250 KB
// before upload (the server cap on the uploaded file is 2 MB).
// Checked at pick time so a huge phone photo fails here with a clear
// message instead of after a full upload to a generic refusal.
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

// Banners render as cards, not full screens, and every home-page
// visitor downloads them: 1280px (~150 KB) is plenty, where 1920px
// banners times thousands of spectators burn Cloudinary bandwidth
// credits on their own. No skip-below shortcut either -- a small-
// byte 1920px banner still gets resized, unless re-encoding would
// grow it (then the original bytes were already cheap to serve).
export async function compressBanner(file: File): Promise<File> {
  return compressImage(file, 1280, 0)
}

export async function compressImage(
  file: File,
  maxEdge: number = MAX_EDGE,
  skipBelowBytes: number = SKIP_BELOW_BYTES,
): Promise<File> {
  if (!file.type.startsWith('image/') || file.size <= skipBelowBytes) return file
  try {
    const bitmap = await createImageBitmap(file)
    const scale = Math.min(1, maxEdge / Math.max(bitmap.width, bitmap.height))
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
