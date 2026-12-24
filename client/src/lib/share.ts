import { toast } from './toast'

// Copy with the same textarea fallback the join-code copy uses, for browsers
// where the async clipboard API is unavailable or refused.
async function copyLink(url: string) {
  try {
    await navigator.clipboard.writeText(url)
  } catch {
    const area = document.createElement('textarea')
    area.value = url
    area.setAttribute('readonly', '')
    area.style.position = 'fixed'
    area.style.opacity = '0'
    document.body.appendChild(area)
    area.select()
    const copied = document.execCommand('copy')
    document.body.removeChild(area)
    if (!copied) throw new Error('copy refused')
  }
  toast.success('Link copied.')
}

// Native share sheet where the browser has one (mostly phones); everywhere
// else the link lands on the clipboard with a toast. Dismissing the share
// sheet is not an error and stays silent; a real share failure still falls
// back to copying so the click always does something.
export async function shareLink(title: string, text: string, url: string) {
  if (typeof navigator.share === 'function') {
    try {
      await navigator.share({ title, text, url })
      return
    } catch (err) {
      if (err instanceof DOMException && err.name === 'AbortError') return
    }
  }
  try {
    await copyLink(url)
  } catch {
    toast.error('Could not copy the link.')
  }
}

export function shareTournament(name: string, slug: string) {
  const url = `${window.location.origin}/tournaments/${slug}`
  return shareLink(`${name} - Clutched`, `Check out ${name} on Clutched.`, url)
}
