import { request } from './client'

/** A user as shown to other users: for the assignee picker and "assigned to" labels. */
export interface UserSummary {
  id: string
  email: string
  displayName: string
  /** The person left the organization; their name then ends in "(plecat)". */
  hasLeft?: boolean
  /** The last day of their leave, while they are on leave. */
  awayUntil?: string | null
}

/** What happens to a task the caller gives someone today. */
export interface UserAbsence {
  /** The last day of their leave; null when they are not on leave. */
  until: string | null
  /** Who gets the task instead of them. */
  goesTo: UserSummary | null
  /** Why it stays with them, when it does. */
  kept: 'noSubstitute' | 'substituteAway' | 'substituteOutsideProject' | 'youAreSubstitute' | null
}

export const usersApi = {
  /** Up to 20 people whose name or email contains the text, ignoring case and diacritics. */
  search: (text: string) => request<UserSummary[]>(`/users?search=${encodeURIComponent(text)}`),
  /**
   * How many open tasks a user already has between two dates (inclusive), leaving out one task
   * when checking for the task being edited.
   */
  workload: (userId: string, from: string, to: string, excludeTaskId?: string) => {
    const query = new URLSearchParams({ from, to })
    if (excludeTaskId) query.set('excludeTaskId', excludeTaskId)
    return request<{ count: number }>(`/users/${userId}/workload?${query}`)
  },
  /** Whether someone is on leave, and where a task given to them now goes. */
  absence: (userId: string, projectId?: string | null) =>
    request<UserAbsence>(`/users/${userId}/absence${projectId ? `?projectId=${projectId}` : ''}`),
}
