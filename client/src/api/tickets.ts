import { api } from '../lib/api'
import type { ApiEnvelope } from '../lib/api'
import { get } from './http'
import type { MyTicket, SupportTicket, TicketList } from '../types'

// Support tickets. Fetch on page open and after an action only — no
// polling, no realtime: the server load stays one small query per visit.

// Fired after any ticket action so the nav badge refreshes without polling.
export const TICKETS_CHANGED = 'vt:tickets-changed'

function changed() {
  window.dispatchEvent(new Event(TICKETS_CHANGED))
}

type TicketResponse = { isSuccess: boolean; message: string; ticket: SupportTicket }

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
  if (input.image) form.append('image', input.image)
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
  if (image) form.append('image', image)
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

export async function openTicketCount(): Promise<number> {
  const data = await get<{ openCount: number }>('/api/tickets/open-count')
  return data.openCount
}
