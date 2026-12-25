/**
 * Riot's own rules, mirrored by the server: a 3-16 character name (spaces
 * inside are normal, "Dark Knight#EG1") and a 3-5 character alphanumeric tag.
 */
export const riotIdPattern = /^[^#]{3,16}#[A-Za-z0-9]{3,5}$/

export function isValidRiotId(value: string): boolean {
  const parts = value.trim().split('#')
  if (parts.length !== 2) return false
  return riotIdPattern.test(`${parts[0].trim()}#${parts[1].trim()}`)
}
