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
