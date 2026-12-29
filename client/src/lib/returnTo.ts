/**
 * Where the user was headed before a guard or an ended session sent them to
 * an auth page, carried as ?from= or location.state.from. Only an internal
 * path is honoured, never an absolute or protocol-relative URL, so a crafted
 * login link cannot bounce a freshly signed-in player off the site.
 *
 * GuestOnly and the login page both read it through here: when the session is
 * set, GuestOnly re-renders synchronously and its redirect wins over the
 * login page's own navigate(), so both have to agree on the destination or
 * the return path is lost.
 */
export function safeReturnTo(search: string, state: unknown): string | null {
  const fromState = (state as { from?: unknown } | null)?.from
  const from = new URLSearchParams(search).get('from')
    ?? (typeof fromState === 'string' ? fromState : null)
  // Control characters (tab/newline) and backslashes anywhere: browsers
  // strip tabs/newlines from URLs, so "/\t/evil.com" reads as
  // protocol-relative after parsing and broke replaceState outright.
  if (
    !from ||
    !from.startsWith('/') ||
    from.startsWith('//') ||
    [...from].some((ch) => ch.charCodeAt(0) < 32 || ch.charCodeAt(0) === 127 || ch === '\\')
  ) {
    return null
  }
  return from
}
