export type MapDTO = {
  id: number
  name: string
  imageUrl: string
  isActive: boolean
}

export type MapListResponse = {
  isSuccess: boolean
  message: string | null
  maps: MapDTO[]
}

export type MapResponse = {
  isSuccess: boolean
  message: string | null
  map: MapDTO | null
}

export type LoginResponse = {
  id: string
  userName: string
  message: string
  isAuthenticated: boolean
  isVerified: boolean
  email: string
  role: string
  token: string
  expiresOn: string
}

export type AuthUser = {
  id: string
  userName: string
  email: string
  role: string
  token: string
  expiresOn: string
}

export type RegisterRequest = {
  userName: string
  discordId: string
  riotId: string
  email: string
  password: string
}

export type RegisterResult = {
  message: string
  email: string
  role: string
}

export type AddAdminRequest = RegisterRequest

export type OtpResult = {
  message: string
  isVerified?: boolean
  isSuccess?: boolean
}

export type ResetResult = {
  message: string
  isAuthenticated: boolean
}

export type TournamentStatus = 'Draft' | 'Registration' | 'Running' | 'Finished'

export type Tournament = {
  id: number
  name: string
  slug: string
  hasLowerBracket: boolean
  registrationOpenAt: string
  registrationCloseAt: string
  status: TournamentStatus
  bracketGeneratedAt: string | null
  teamCount: number
  registrationOpen: boolean
  createdAt: string
}

export type TournamentList = {
  isSuccess: boolean
  message: string | null
  tournaments: Tournament[]
}

export type TournamentResult = {
  isSuccess: boolean
  message: string | null
  tournament: Tournament | null
}

export type TeamMember = {
  userId: string
  userName: string
  riotId: string
  discordId: string
  role: 'Captain' | 'Player'
  joinedAt: string
}

export type TeamStatus = 'Incomplete' | 'Registered' | 'WithdrawalRequested' | 'Withdrawn'

export type Team = {
  id: number
  tournamentId: number
  tournamentName: string
  name: string
  captainUserId: string
  status: TeamStatus
  memberCount: number
  minMembers: number
  maxMembers: number
  pendingInvites: number
  inviteSlotsLeft: number
  createdAt: string
  members: TeamMember[]
}

export type TeamList = {
  isSuccess: boolean
  message: string | null
  teams: Team[]
}

export type TeamResult = {
  isSuccess: boolean
  message: string | null
  team: Team | null
}

export type Invite = {
  id: number
  teamId: number
  teamName: string
  tournamentId: number
  tournamentName: string
  invitedRiotId: string | null
  invitedEmail: string | null
  invitedUserName: string
  status: 'Pending' | 'Accepted' | 'Declined' | 'Expired' | 'Cancelled'
  createdAt: string
  expiresAt: string
  respondedAt: string | null
}

export type InviteList = {
  isSuccess: boolean
  message: string | null
  invites: Invite[]
}

export type InviteResult = {
  isSuccess: boolean
  message: string | null
  invite: Invite | null
}