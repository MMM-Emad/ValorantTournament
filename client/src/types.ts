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
