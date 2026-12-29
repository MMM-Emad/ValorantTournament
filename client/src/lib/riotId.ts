/**
 * Riot's own rules, mirrored by the server: a 3-16 character name (spaces
 * inside are normal, "Dark Knight#EG1") and a 3-5 character alphanumeric tag.
 */
export const riotIdPattern = /^[^#]{3,16}#[A-Za-z0-9]{3,5}$/

export function isValidRiotId(value: string): boolean {
  const parts = value.trim().split('#')
  if (parts.length !== 2) return false
  const normalized = `${parts[0].trim()}#${parts[1].trim()}`
  // The DTOs cap the whole id at 22; spaces around the # must not push a
  // name the pattern accepts past what the server will take.
  return normalized.length <= 22 && riotIdPattern.test(normalized)
}
