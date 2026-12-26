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

// The share button copies the tournament link, nothing else: no native share
// sheet, so the click always lands the link on the clipboard with a toast.
export async function shareTournament(slug: string) {
  const url = `${window.location.origin}/tournaments/${slug}`
  try {
    await copyLink(url)
  } catch {
    toast.error('Could not copy the link.')
  }
}
