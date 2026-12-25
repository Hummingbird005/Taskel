import { countLabel } from './text'

/** From how many days before a token expires its owner is warned; the first email goes then too. */
export const WARN_DAYS = 14

const DAY_MS = 86_400_000

/** Whether a token that still works expires within {@link WARN_DAYS}. */
export function expiresSoon(expiresAt: string | null, now: number = Date.now()): boolean {
  if (!expiresAt) return false
  const left = new Date(expiresAt).getTime() - now
  return left > 0 && left <= WARN_DAYS * DAY_MS
}

/** "azi", "mâine", "peste 9 zile": by the calendar, in the user's time zone. */
export function expiresIn(expiresAt: string, now: Date = new Date()): string {
  const at = new Date(expiresAt)
  const midnight = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()
  const days = Math.round((midnight(at) - midnight(now)) / DAY_MS)
  if (days <= 0) return 'azi'
  return days === 1 ? 'mâine' : `peste ${countLabel(days, 'zi', 'zile')}`
}
