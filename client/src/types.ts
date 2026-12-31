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
  email: string
  role: string
  // Session flags: an ordinary player skips the managed-list and
  // invites-list calls entirely when these say both are empty.
  hasManagedTournaments: boolean
  pendingInvitesCount: number
  token: string
  expiresOn: string
}

export type AuthUser = {
  id: string
  userName: string
  email: string
  role: string
  // Optional only because a session stored before these flags existed has
  // neither: undefined means unknown, so the client fetches as it used to
  // until the next login or token refresh fills them in.
  hasManagedTournaments?: boolean
  pendingInvitesCount?: number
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

export type AddAdminRequest = RegisterRequest

export type ProfileChange = {
  id: number
  field: string
  oldValue: string | null
  newValue: string | null
  createdAt: string
}

export type Profile = {
  id: string
  userName: string
  email: string
  discordId: string
  riotId: string
  createdAt: string
  recentChanges: ProfileChange[]
}

export type ProfileResult = {
  isSuccess: boolean
  message: string
  profile: Profile | null
}

export type OtpResult = {
  message: string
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
  bannerUrl: string | null
  rules: string | null
  discordInviteUrl: string | null
  teamCount: number
  registrationOpen: boolean
  // Winner of the terminal match, set by the API on Finished tournaments.
  championName: string | null
  createdAt: string
}

export type TournamentList = {
  isSuccess: boolean
  message: string | null
  tournaments: Tournament[]
}

export type TournamentAdmin = {
  userId: string
  userName: string
  email: string
  addedByUserId: string
  addedByName: string
  addedAt: string
}

export type TournamentAdminList = {
  isSuccess: boolean
  message: string | null
  admins: TournamentAdmin[]
}

export type TournamentAdminResult = {
  isSuccess: boolean
  message: string | null
  admin: TournamentAdmin | null
}

export type TournamentResult = {
  isSuccess: boolean
  message: string | null
  tournament: Tournament | null
}

// The admin players directory. A main admin gets every account; a tournament
// admin only the players of the tournaments they run, emails included so
// they can reach their own registrants directly.
export type PlayerMembership = {
  tournamentId: number
  tournamentName: string
  teamId: number
  teamName: string
  role: string
  teamStatus: string
}

export type PlayerDirectoryEntry = {
  userId: string
  userName: string
  email: string
  riotId: string
  discordId: string
  isMainAdmin: boolean
  memberships: PlayerMembership[]
}

export type PlayerDirectory = {
  isSuccess: boolean
  message: string | null
  isMainAdmin: boolean
  truncated: boolean
  totalCount: number
  page: number
  pageSize: number
  tournaments: { id: number; name: string }[]
  players: PlayerDirectoryEntry[]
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
  tournamentSlug: string
  tournamentStatus: string
  registrationOpen: boolean
  name: string
  captainUserId: string
  joinCode: string | null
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
  captainUserName: string | null
  status: 'Pending' | 'Accepted' | 'Declined' | 'Expired' | 'Cancelled'
  createdAt: string
  expiresAt: string
  respondedAt: string | null
}

export type InviteList = {
  isSuccess: boolean
  message: string | null
  invites: Invite[]
  sentInvites?: Invite[]
}

export type InviteResult = {
  isSuccess: boolean
  message: string | null
  invite: Invite | null
}

export type MatchStatus = 'Scheduled' | 'AwaitingResult' | 'Done' | 'Bye' | 'Forfeit'

export type MatchMap = {
  mapNumber: number
  mapId: number
  mapName: string
  sidePickedByTeamId: number | null
  pickedSide: 'Attack' | 'Defense' | null
  winnerTeamId: number | null
  teamAScore: number | null
  teamBScore: number | null
  resultEnteredAt: string | null
}

export type Match = {
  id: number
  tournamentId: number
  tournamentName: string
  tournamentSlug: string
  roundId: number
  roundName: string
  roundNumber: number
  isLowerBracket: boolean
  positionInRound: number
  bestOf: number
  teamAId: number | null
  teamAName: string | null
  teamBId: number | null
  teamBName: string | null
  teamACaptainUserId?: string | null
  teamBCaptainUserId?: string | null
  scheduledAt: string | null
  status: MatchStatus
  winnerTeamId: number | null
  winnerName: string | null
  teamAScore: number
  teamBScore: number
  teamAMapWins: number
  teamBMapWins: number
  nextMatchId: number | null
  loserNextMatchId: number | null
  confirmedAt: string | null
  resultLocked: boolean
  canRevert: boolean
  ownScheduledAt: string | null
  scheduledAtInherited: boolean
  isLocked: boolean
  maps: MatchMap[]
}

export type BracketRound = {
  id: number
  roundNumber: number
  name: string
  isLowerBracket: boolean
  bestOf: number
  scheduledAt: string | null
  matches: Match[]
}

export type Bracket = {
  tournamentId: number
  tournamentName: string
  hasLowerBracket: boolean
  bracketGeneratedAt: string | null
  bracketPublishedAt: string | null
  teamCount: number
  upperBracket: BracketRound[]
  lowerBracket: BracketRound[]
  grandFinal: Match | null
  grandFinalRoundId: number | null
  grandFinalRoundScheduledAt: string | null
}

export type BracketResponse = {
  isSuccess: boolean
  message: string | null
  bracket: Bracket | null
}

export type MatchListResponse = {
  isSuccess: boolean
  message: string | null
  matches: Match[]
}

export type MatchResponse = {
  isSuccess: boolean
  message: string | null
  match: Match | null
}

export type MatchResultLog = {
  id: number
  teamAScore: number
  teamBScore: number
  winnerTeamId: number | null
  screenshotUrl: string | null
  enteredByAdminId: string
  createdAt: string
}

export type MatchResultLogListResponse = {
  isSuccess: boolean
  message: string | null
  logs: MatchResultLog[]
}

export type VetoMap = {
  id: number
  name: string
  imageUrl: string
}

export type VetoStep = {
  stepNumber: number
  teamId: number
  teamName: string
  action: 'Ban' | 'Pick' | 'SidePick'
  mapId: number | null
  mapName: string | null
  side: 'Attack' | 'Defense' | null
  actedAt: string | null
  actedByAdmin: boolean
}

export type VetoMapResult = {
  mapNumber: number
  mapId: number
  mapName: string
  sidePickedByTeamId: number | null
  pickedSide: 'Attack' | 'Defense' | null
}

export type Veto = {
  id: number
  matchId: number
  bestOf: number
  state: 'Pending' | 'InProgress' | 'Completed' | 'Cancelled'
  firstPickTeamId: number
  firstPickTeamName: string
  otherTeamId: number
  otherTeamName: string
  currentStepNumber: number
  totalSteps: number
  currentStepTeamId: number | null
  currentStepAction: 'Ban' | 'Pick' | 'SidePick' | null
  startedAt: string
  completedAt: string | null
  steps: VetoStep[]
  availableMaps: VetoMap[]
  maps: VetoMapResult[]
}

export type VetoResponse = {
  isSuccess: boolean
  message: string | null
  veto: Veto | null
}

export type ChatMessage = {
  id: number
  senderUserId: string
  senderName: string
  type: 'Text' | 'Image' | 'System'
  body: string | null
  imageUrl: string | null
  sentAt: string
  // Null is the shared room; a team id is that team's private admin chat.
  teamId: number | null
}

// A private admin chat the signed-in user may open, as the server lists it.
export type ChatChannel = {
  teamId: number
  teamName: string
}

export type FeedbackDTO = {
  id: number
  name: string | null
  email: string | null
  message: string
  createdAt: string
  userId: string | null
}

export type FeedbackListResponse = {
  isSuccess: boolean
  message: string | null
  items: FeedbackDTO[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export type TicketCategory = 'Account' | 'Tournament' | 'Match' | 'Other'

export type TicketMessage = {
  id: number
  senderUserId: string
  senderName: string
  fromAdmin: boolean
  body: string | null
  imageUrl: string | null
  sentAt: string
}

export type SupportTicket = {
  id: number
  title: string
  category: TicketCategory
  status: 'Open' | 'Closed'
  tournamentId: number | null
  tournamentName: string | null
  userId: string | null
  userName: string
  isGuest: boolean
  guestEmail: string | null
  createdAt: string
  lastMessageAt: string
  closedAt: string | null
  unreadForAdmin: boolean
  unreadForUser: boolean
  messageCount: number
  messages: TicketMessage[]
}

export type MyTicket = {
  open: SupportTicket | null
  latestClosed: SupportTicket | null
}

export type TicketListItem = {
  id: number
  title: string
  category: TicketCategory
  status: 'Open' | 'Closed'
  tournamentId: number | null
  tournamentName: string | null
  userName: string
  isGuest: boolean
  guestEmail: string | null
  createdAt: string
  lastMessageAt: string
  unreadForAdmin: boolean
  messageCount: number
}

export type TicketList = {
  items: TicketListItem[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
  openCount: number
}
