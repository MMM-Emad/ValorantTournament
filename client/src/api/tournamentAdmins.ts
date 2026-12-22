import { del, get, post } from './http'
import type { TournamentAdminList, TournamentAdminResult } from '../types'

// The admins of one tournament. A main admin, or an admin of that tournament.
export async function listTournamentAdmins(tournamentId: number): Promise<TournamentAdminList> {
  return get<TournamentAdminList>(`/api/tournamentadmin/tournament/${tournamentId}`)
}

// Main admin only, by email address. The account has to exist already.
export async function addTournamentAdmin(
  tournamentId: number,
  email: string,
): Promise<TournamentAdminResult> {
  return post<TournamentAdminResult>(`/api/tournamentadmin/tournament/${tournamentId}`, {
    email: email.trim(),
  })
}

// Main admin only. Takes effect immediately: no cascade, the tournament stays as it is.
export async function removeTournamentAdmin(
  tournamentId: number,
  userId: string,
): Promise<TournamentAdminResult> {
  return del<TournamentAdminResult>(
    `/api/tournamentadmin/tournament/${tournamentId}/admin/${userId}`,
  )
}