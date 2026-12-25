import { request } from './client'
import type { TaskPriority } from './tasks'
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
  /** Back from a leave: the tasks the substitute got; null when there are none, or they were seen. */
  summary: ReturnedTask[] | null
}

export interface ReturnedTask {
  id: string
  title: string
  dueDate: string | null
  /** The user handed it over themselves; otherwise it came while they were away. */
  handedOver: boolean
  /** Who has it, or completed it; null while it waits for a group. */
  with: UserSummary | null
  group: string | null
  isCompleted: boolean
  completedAt: string | null
}

export interface HandoverTask {
  id: string
  title: string
  dueDate: string | null
  priority: TaskPriority
  project: string | null
  /** The user created it. */
  own: boolean
  /** Why it cannot go to the substitute. */
  blocked: 'outsideProject' | 'waitingForAnswers' | null
}

/** The user's open tasks, and who can take them over now (null: nobody). */
export interface Handover {
  substitute: UserSummary | null
  tasks: HandoverTask[]
}

export const absenceApi = {
  get: () => request<Absence>('/absence'),
  save: (from: string, until: string, substituteId: string | null) =>
    request<Absence>('/absence', { method: 'PUT', body: JSON.stringify({ from, until, substituteId }) }),
  /** Ends the leave now, or gives up the one to come. */
  end: () => request<Absence>('/absence', { method: 'DELETE' }),
  /** The summary on return was read: it is not shown again. */
  summarySeen: () => request<Absence>('/absence/summary', { method: 'DELETE' }),
  handover: () => request<Handover>('/absence/handover'),
  /** Gives tasks to the substitute now, all or none; returns what is left. */
  handOver: (taskIds: string[]) => request<Handover>('/absence/handover', { method: 'POST', body: JSON.stringify({ taskIds }) }),
}
