import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import { get, toApiError } from './http'
import type { MyTicket, SupportTicket, TicketList } from '../types'
import { compressImage } from '../lib/imageUpload'

// Support tickets. Fetch on page open and after an action only — no
// polling, no realtime: the server load stays one small query per visit.

// Fired after any ticket action so the nav badge refreshes without polling.
export const TICKETS_CHANGED = 'vt:tickets-changed'

function changed() {
  window.dispatchEvent(new Event(TICKETS_CHANGED))
}

type TicketResponse = {
  isSuccess: boolean
  message: string
  deleted?: boolean
  ticket: SupportTicket
}

export async function getMyTicket(): Promise<MyTicket> {
  const data = await get<{ open: SupportTicket | null; latestClosed: SupportTicket | null }>(
    '/api/tickets/mine',
  )
  return { open: data.open, latestClosed: data.latestClosed }
}

export async function createTicket(input: {
  title: string
  category: string
  tournamentId: number | null
  body: string
  image: File | null
}): Promise<SupportTicket> {
  const form = new FormData()
  form.append('title', input.title)
  form.append('category', input.category)
  if (input.tournamentId) form.append('tournamentId', String(input.tournamentId))
  if (input.body.trim()) form.append('body', input.body.trim())
  if (input.image) form.append('image', await compressImage(input.image))
  const { data } = await api.post<ApiEnvelope<TicketResponse>>('/api/tickets', form)
  changed()
  return data.data.ticket
}

export async function replyTicket(
  id: number,
  body: string,
  image: File | null,
): Promise<SupportTicket> {
  const form = new FormData()
  if (body.trim()) form.append('body', body.trim())
  if (image) form.append('image', await compressImage(image))
  const { data } = await api.post<ApiEnvelope<TicketResponse>>(`/api/tickets/${id}/reply`, form)
  changed()
  return data.data.ticket
}

export async function closeTicket(id: number): Promise<SupportTicket> {
  const { data } = await api.post<ApiEnvelope<TicketResponse>>(`/api/tickets/${id}/close`)
  changed()
  return data.data.ticket
}

export async function listTickets(page: number, search: string): Promise<TicketList> {
  return get<TicketList>('/api/tickets', { page, search: search || undefined })
}

export async function getTicket(id: number): Promise<SupportTicket> {
  const data = await get<TicketResponse>(`/api/tickets/${id}`)
  changed()
  return data.ticket
}

// Guest tickets: no account, the emailed secret link is the credential.
// Creating one returns no ticket — the link arrives by email only.
export async function createGuestTicket(input: {
  name: string
  email: string
  title: string
  body: string
  image: File | null
  website: string
}): Promise<string> {
  const form = new FormData()
  form.append('name', input.name)
  form.append('email', input.email)
  form.append('title', input.title)
  if (input.body.trim()) form.append('body', input.body.trim())
  if (input.image) form.append('image', await compressImage(input.image))
  if (input.website) form.append('website', input.website)
  const { data } = await api.post<ApiEnvelope<TicketResponse>>('/api/tickets/guest', form)
  return data.data.message
}

// The guest token goes in a header on fixed routes, never in the URL:
// paths are written to proxy/access logs, headers are not.
const guestHeaders = (token: string) => ({ 'X-Guest-Token': token })

export async function getGuestTicket(token: string): Promise<SupportTicket> {
  try {
    const { data } = await api.get<ApiEnvelope<TicketResponse>>('/api/tickets/guest', {
      headers: guestHeaders(token),
    })
    return data.data.ticket
  } catch (error) {
    throw toApiError(error)
  }
}

export async function replyGuestTicket(
  token: string,
  body: string,
  image: File | null,
): Promise<SupportTicket> {
  const form = new FormData()
  if (body.trim()) form.append('body', body.trim())
  if (image) form.append('image', await compressImage(image))
  const { data } = await api.post<ApiEnvelope<TicketResponse>>('/api/tickets/guest/reply', form, {
    headers: guestHeaders(token),
  })
  return data.data.ticket
}

// Closing a guest ticket deletes it outright; the response carries the
// last snapshot plus the deleted flag.
export async function closeGuestTicket(
  token: string,
): Promise<{ ticket: SupportTicket; deleted: boolean }> {
  const { data } = await api.post<ApiEnvelope<TicketResponse>>('/api/tickets/guest/close', null, {
    headers: guestHeaders(token),
  })
  return { ticket: data.data.ticket, deleted: data.data.deleted ?? false }
}

export async function resendGuestLink(email: string, website: string): Promise<string> {
  const { data } = await api.post<ApiEnvelope<TicketResponse>>('/api/tickets/guest/resend-link', {
    email,
    website: website || undefined,
  })
  return data.data.message
}

export async function openTicketCount(): Promise<number> {
  const data = await get<{ openCount: number }>('/api/tickets/open-count')
  return data.openCount
}
