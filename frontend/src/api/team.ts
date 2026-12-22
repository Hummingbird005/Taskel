import { request } from './client'
import type { TaskArchivePage, TaskItem, TaskPriority } from './tasks'
import type { UserSummary } from './users'
import type { UserRole } from './auth'

/** Workload figures for one person, or summed for a department. */
export interface TeamStats {
  open: number
  overdue: number
  dueToday: number
  dueNext7Days: number
  highPriorityOpen: number
  completedLast7Days: number
  completedLast30Days: number
}

export interface TeamMember {
  user: UserSummary
  role: UserRole
  stats: TeamStats
}

export interface Team {
  /** The department shown; null when the manager has none set. */
  department: string | null
  /** The departments the caller may look at. */
  departments: string[]
  members: TeamMember[]
  totals: TeamStats
  /** Open tasks left by people who moved or left, waiting for the manager. */
  toReassign: number
  /** For administrators: open tasks left by people who had no department. */
  toReassignWithoutDepartment: number
}

/** A task waiting in the department's "De realocat" list. */
export interface ReassignEntry {
  task: TaskItem
  /** Who held it when they moved. */
  from: UserSummary
  /** The department they are in now (null: none). */
  nowIn: string | null
  /** When it joined the list. */
  since: string
}

/** A task as placed on the team calendar. */
export interface CalendarTask {
  id: string
  title: string
  startDate: string | null
  dueDate: string
  priority: TaskPriority
}

export interface CalendarMember {
  user: UserSummary
  /** Open tasks with a due date that fall, at least partly, inside the period. */
  tasks: CalendarTask[]
  /** Open tasks without a due date, which the calendar cannot place. */
  unscheduled: number
}

export interface TeamCalendar {
  department: string | null
  from: string
  to: string
  members: CalendarMember[]
}

/** Someone whose completed tasks are in a department's archive. */
export interface ArchivePerson {
  user: UserSummary
  /** Whether they are in the department now. */
  isMember: boolean
  /** For someone who has moved: the department they are in now (null: none). */
  department: string | null
}

/** Where a manager moves a task, and why. */
export interface Reschedule {
  dueDate: string | null
  priorityLevel: number | null
  reason: string
}

export const teamApi = {
  /** The department's open, dated tasks per person, for the days from..to (YYYY-MM-DD, inclusive). */
  calendar: (from: string, to: string, department?: string | null) => {
    const query = new URLSearchParams({ from, to })
    if (department) query.set('department', department)
    return request<TeamCalendar>(`/team/calendar?${query}`)
  },
  /** @param today The viewer's local date (YYYY-MM-DD), so "overdue" matches what they see elsewhere. */
  get: (today: string, department?: string | null) => {
    const query = new URLSearchParams({ today })
    if (department) query.set('department', department)
    return request<Team>(`/team?${query}`)
  },
  /** Every task the department's people are responsible for: open ones, and those completed in the last two weeks. */
  tasks: (department?: string | null) =>
    request<TaskItem[]>(`/team/tasks${department ? `?${new URLSearchParams({ department })}` : ''}`),
  /**
   * Moves a task one of the manager's people is responsible for to a day (null: none) and a level (null: none), for
   * a reason the person is told and that stays in the task's history. A taken level pushes the others down.
   */
  reschedule: (taskId: string, change: Reschedule) =>
    request<TaskItem>(`/team/tasks/${taskId}/schedule`, { method: 'PUT', body: JSON.stringify(change) }),
  /**
   * The tasks a person is responsible for in the department, in full, for reading: open ones and those completed in
   * the last 30 days. Also for someone who has moved to another department, for what they did in this one.
   */
  memberTasks: (userId: string, department?: string | null) =>
    request<TaskItem[]>(`/team/members/${userId}/tasks${department ? `?${new URLSearchParams({ department })}` : ''}`),
  /** The department's completed tasks, 50 at a time, newest first; `before` is the previous page's `next`. */
  archive: (department: string | null, options: { before?: string | null; person?: string | null; search?: string }) => {
    const query = new URLSearchParams()
    if (department) query.set('department', department)
    if (options.before) query.set('before', options.before)
    if (options.person) query.set('person', options.person)
    if (options.search?.trim()) query.set('search', options.search.trim())
    return request<TaskArchivePage>(`/team/archive?${query}`)
  },
  /**
   * The open tasks left by people who moved or left, oldest first. `null`: those of people who had no department
   * (administrators only).
   */
  toReassign: (department: string | null) =>
    request<ReassignEntry[]>(
      `/team/reassign?${department === null ? 'withoutDepartment=true' : new URLSearchParams({ department })}`,
    ),
  /** Gives waiting tasks to one person of the department, with a message for them (optional). */
  reassign: (taskIds: string[], assigneeId: string, note: string) =>
    request<TaskItem[]>('/team/reassign', {
      method: 'POST',
      body: JSON.stringify({ taskIds, assigneeId, note: note.trim() || null }),
    }),
  /** Whose work the archive holds: the department's people, and those who have since moved. */
  archivePeople: (department: string | null) =>
    request<ArchivePerson[]>(`/team/archive/people${department ? `?${new URLSearchParams({ department })}` : ''}`),
}
