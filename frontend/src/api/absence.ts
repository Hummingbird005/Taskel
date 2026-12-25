import { request } from './client'
import type { UserSummary } from './users'

export interface AbsencePeriod {
  from: string
  until: string
}

/** The signed-in user's own leave, under way or coming; no dates when there is none. */
export interface Absence {
  from: string | null
  until: string | null
  /** It is under way today. */
  active: boolean
  substitute: UserSummary | null
  /** The substitute's own leave, when the two overlap. */
  substituteAway: AbsencePeriod | null
  /** The people who chose the user as their substitute. */
  replacing: (AbsencePeriod & { user: UserSummary })[]
}

export const absenceApi = {
  get: () => request<Absence>('/absence'),
  save: (from: string, until: string, substituteId: string | null) =>
    request<Absence>('/absence', { method: 'PUT', body: JSON.stringify({ from, until, substituteId }) }),
  /** Ends the leave now, or gives up the one to come. */
  end: () => request<Absence>('/absence', { method: 'DELETE' }),
}
