import { del, get, post, put } from './http'
import type { Invite, InviteList, InviteResult, Team, TeamList, TeamResult } from '../types'

export async function listTeams(tournamentId: number): Promise<Team[]> {
  const result = await get<TeamList>(`/api/team/tournament/${tournamentId}`)
  return result?.teams ?? []
}

export async function getTeam(id: number): Promise<Team | null> {
  const result = await get<TeamResult>(`/api/team/${id}`)
  return result?.team ?? null
}

export async function listMyTeams(): Promise<Team[]> {
  const result = await get<TeamList>('/api/team/mine')
  return result?.teams ?? []
}

export async function createTeam(tournamentId: number, name: string): Promise<Team | null> {
  const result = await post<TeamResult>('/api/team', { tournamentId, name })
  return result?.team ?? null
}

export async function joinTeamByCode(code: string): Promise<Team | null> {
  const result = await post<TeamResult>('/api/team/join', { code })
  return result?.team ?? null
}

export async function rotateJoinCode(teamId: number): Promise<Team | null> {
  const result = await post<TeamResult>(`/api/team/${teamId}/join-code`)
  return result?.team ?? null
}

export async function updateTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}`, { name })
}

// The admin path: still works after registration closed, which is when a captain
// can no longer fix the name themselves.
export async function renameTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}/name`, { name })
}

export async function deleteTeam(id: number) {
  return del<unknown>(`/api/team/${id}`)
}

export async function listTeamInvites(teamId: number): Promise<Invite[]> {
  const result = await get<InviteList>(`/api/team/${teamId}/invites`)
  return result?.invites ?? []
}

export async function listMyInvites(): Promise<{ invites: Invite[]; sentInvites: Invite[] }> {
  const result = await get<InviteList>('/api/team/invites/mine')
  return { invites: result?.invites ?? [], sentInvites: result?.sentInvites ?? [] }
}

export async function invitePlayer(teamId: number, target: { riotId: string }) {
  return post<InviteResult | null>(`/api/team/${teamId}/invites`, target)
}

export async function acceptInvite(inviteId: number) {
  return post<InviteResult>(`/api/team/invites/${inviteId}/accept`)
}

export async function declineInvite(inviteId: number) {
  return post<InviteResult>(`/api/team/invites/${inviteId}/decline`)
}

export async function cancelInvite(inviteId: number) {
  return del<unknown>(`/api/team/invites/${inviteId}`)
}

export async function removeMember(teamId: number, userId: string) {
  return del<TeamResult>(`/api/team/${teamId}/members/${userId}`)
}

export async function leaveTeam(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/leave`)
}

export async function withdrawTeam(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw`)
}

export async function approveWithdrawal(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw/approve`)
}

export async function rejectWithdrawal(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/withdraw/reject`)
}

export async function disqualifyTeam(teamId: number) {
  return post<TeamResult>(`/api/team/${teamId}/disqualify`)
}

export async function transferCaptain(teamId: number, newCaptainUserId: string) {
  return post<TeamResult>(`/api/team/${teamId}/captain`, { newCaptainUserId })
}
