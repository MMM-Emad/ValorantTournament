// Pre-compression ceiling at pick time: a 6-12 MB phone photo usually
// compresses to a few hundred KB below, so refusing it at 5 MB (the old
// limit) blocked exactly the screenshots players actually have. 20 MB
// still stops a huge file from being decoded in the tab, and the
// compressed output is checked against the server's 2 MB cap before
// upload, so nothing oversized is sent either way.
export const MAX_IMAGE_BYTES = 20 * 1024 * 1024

// The server cap on the uploaded file, applied to the compressed
// output in compressImage below — every upload path (ticket, guest
// ticket, match chat, banner) goes through it.
export const MAX_UPLOAD_BYTES = 2 * 1024 * 1024

export function imageSizeError(file: File | null): string | null {
  if (!file || file.size <= MAX_IMAGE_BYTES) return null
  return `That image is ${(file.size / (1024 * 1024)).toFixed(1)} MB. The limit is 20 MB — crop or compress it and try again.`
}

function compressedSizeError(file: File): string {
  return `That image is still ${(file.size / (1024 * 1024)).toFixed(1)} MB after compression. The upload limit is 2 MB — crop it or use a smaller image and try again.`
}

// Screenshots arrive as 1080p PNGs of 2-5 MB. Cloudinary's free tier
// meters storage+bandwidth in credits, so a 300-team tournament of raw
// PNGs can exhaust a month of quota mid-event. Re-encode in the browser
// (no transformation credits): cap the long edge at 1920px and encode
// WebP, falling back to JPEG, at a quality that keeps scoreboard text
// readable. Anything already small, undecodable, or that would grow is
// uploaded untouched — unless it is over the upload cap, in which case
// it is refused here with a clear message instead of after a full
// upload to a generic server refusal.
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
  const compressed = await reencode(file, maxEdge, skipBelowBytes)
  if (compressed.size > MAX_UPLOAD_BYTES) throw new Error(compressedSizeError(compressed))
  return compressed
}

async function reencode(
  file: File,
  maxEdge: number,
  skipBelowBytes: number,
): Promise<File> {
  if (!file.type.startsWith('image/') || file.size <= skipBelowBytes) return file
  let bitmap: ImageBitmap | undefined
  let canvas: HTMLCanvasElement | undefined
  try {
    bitmap = await createImageBitmap(file)
    const scale = Math.min(1, maxEdge / Math.max(bitmap.width, bitmap.height))
    canvas = document.createElement('canvas')
    // Math.max(1, ...): an extreme aspect ratio (a 10000x1 strip)
    // rounds the short edge to 0, and a 0-sized canvas encodes
    // nothing — the original then uploaded untouched, over the cap.
    canvas.width = Math.max(1, Math.round(bitmap.width * scale))
    canvas.height = Math.max(1, Math.round(bitmap.height * scale))
    const context = canvas.getContext('2d')
    if (!context) return file
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    for (const [type, extension] of [
      ['image/webp', 'webp'],
      ['image/jpeg', 'jpg'],
    ] as const) {
      if (type === 'image/jpeg') {
        // JPEG has no alpha: transparent pixels would encode as black.
        // Paint the site's background behind the image first (only for
        // JPEG — WebP keeps its transparency). destination-over fills
        // behind what is already drawn, so opaque pixels are untouched.
        context.globalCompositeOperation = 'destination-over'
        context.fillStyle = '#07090d'
        context.fillRect(0, 0, canvas.width, canvas.height)
        context.globalCompositeOperation = 'source-over'
      }
      const blob = await new Promise<Blob | null>((resolve) =>
        canvas!.toBlob(resolve, type, 0.82),
      )
      if (blob && blob.type === type && blob.size < file.size) {
        const name = file.name.replace(/\.[^.]+$/, '') + '.' + extension
        return new File([blob], name, { type })
      }
    }
    return file
  } catch {
    return file
  } finally {
    // A 20 MB phone photo decodes to a large bitmap and canvas; release
    // both on every path, including a decode/encode error, instead of
    // waiting for GC on a phone that just did this several times.
    bitmap?.close()
    if (canvas) canvas.width = canvas.height = 0
  }
}
