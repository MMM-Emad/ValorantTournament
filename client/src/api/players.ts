import { get } from './http'
import type { PlayerDirectory } from '../types'

// The admin players directory. The server scopes it: every account for a
// main admin, only their own tournaments' players for a tournament admin.
export async function listPlayers(): Promise<PlayerDirectory> {
  return get<PlayerDirectory>('/api/players')
}
