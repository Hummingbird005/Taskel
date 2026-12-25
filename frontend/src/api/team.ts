import type { Absence, AbsencePeriod } from './absence'
import { attachmentsApi } from './attachments'
import { request } from './client'
import type { TaskArchivePage, TaskItem, TaskPriority } from './tasks'
import type { MilestoneProgress } from './projects'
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
  members: TeamMember[]
  totals: TeamStats
  /** Open tasks left by people who moved or left, waiting for the manager. */
  toReassign: number
}

export type ProjectRisk = 'none' | 'watch' | 'high'
export type ProjectRiskReason = 'overdue' | 'pastEnd' | 'endNear' | 'milestoneLate'

/** A project's workload on Echipă → Proiecte. */
export interface ProjectWorkload {
  id: string
  name: string
  status: 'active' | 'closed'
  lead: UserSummary | null
  startDate: string | null
  endDate: string | null
  /** The department the figures are limited to; null when they cover the whole project. */
  department: string | null
  open: number
  overdue: number
  dueNext7Days: number
  completed: number
  completedLast30Days: number
  /** Completed out of all, 0–100. */
  progress: number
  /** Days until the end date, negative once passed; null without one. */
  daysLeft: number | null
  risk: ProjectRisk
  riskReasons: ProjectRiskReason[]
  /** Up to three open tasks with the nearest due dates. */
  upcoming: { id: string; title: string; dueDate: string; responsible: UserSummary | null }[]
  people: { user: UserSummary; open: number; overdue: number; completedLast30Days: number }[]
  /** The first milestone not done yet. */
  nextMilestone: MilestoneProgress | null
  /** Milestones whose due date passed with tasks open. */
  lateMilestones: number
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
  /** Their leave, when it touches the period. */
  away: AbsencePeriod | null
  /** Who gets their new tasks during it. */
  substitute: UserSummary | null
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

/** Where the lists of „De realocat” are read and handled. */
const reassignAt = (path: string, attachmentUrl: (task: TaskItem, id: string) => string) => ({
  /** The open tasks left by people who moved or left, oldest first. `null`: those of people who had no department. */
  held: (department: string | null) => request<ReassignEntry[]>(`${path}${departmentQuery(department)}`),
  /**
   * The open tasks whose creator moved or left while someone else held them: they wait for a new creator, who gets
   * the answer. `null`: those of creators who had no department.
   */
  created: (department: string | null) => request<ReassignEntry[]>(`${path}/creators${departmentQuery(department)}`),
  /** Gives waiting tasks to one person, or (`'group'`) back to the group each was taken from, with a message (optional). */
  give: (taskIds: string[], to: string | 'group', note: string) =>
    request<TaskItem[]>(path, {
      method: 'POST',
      body: JSON.stringify(
        to === 'group'
          ? { taskIds, toGroup: true, note: note.trim() || null }
          : { taskIds, assigneeId: to, note: note.trim() || null },
      ),
    }),
  /** Makes one person the creator of tasks waiting for one. */
  chooseCreator: (taskIds: string[], creatorId: string, note: string) =>
    request<TaskItem[]>(`${path}/creator`, {
      method: 'POST',
      body: JSON.stringify({ taskIds, creatorId, note: note.trim() || null }),
    }),
  attachmentUrl,
})

const departmentQuery = (department: string | null) => (department === null ? '' : `?${new URLSearchParams({ department })}`)

export type ReassignApi = ReturnType<typeof reassignAt>

/** The department's own lists, for its manager, who gives the tasks to people in it. */
export const teamReassignApi = reassignAt('/team/reassign', (task, id) =>
  attachmentsApi.memberDownloadUrl(task.assignee?.id ?? task.createdBy.id, task.id, id),
)
/** Every department's lists, for the administrators, who give the tasks to anyone. */
export const adminReassignApi = reassignAt('/admin/reassign', (task, id) => attachmentsApi.waitingDownloadUrl(task.id, id))

export const teamApi = {
  /** The leave of someone in the manager's department. */
  memberAbsence: (userId: string) => request<Absence>(`/team/members/${userId}/absence`),
  saveMemberAbsence: (userId: string, from: string, until: string, substituteId: string | null) =>
    request<Absence>(`/team/members/${userId}/absence`, { method: 'PUT', body: JSON.stringify({ from, until, substituteId }) }),
  endMemberAbsence: (userId: string) => request<Absence>(`/team/members/${userId}/absence`, { method: 'DELETE' }),
  /** The department's open, dated tasks per person, for the days from..to (YYYY-MM-DD, inclusive). */
  calendar: (from: string, to: string, department?: string | null, projectId?: string | null) => {
    const query = new URLSearchParams({ from, to })
    if (department) query.set('department', department)
    if (projectId) query.set('projectId', projectId)
    return request<TeamCalendar>(`/team/calendar?${query}`)
  },
  /** @param today The viewer's local date (YYYY-MM-DD), so "overdue" matches what they see elsewhere. */
  get: (today: string, projectId?: string | null) => {
    const query = new URLSearchParams({ today })
    if (projectId) query.set('projectId', projectId)
    return request<Team>(`/team?${query}`)
  },
  /** The projects of the department's people, with their workload and risk, those at risk first. */
  projects: (today: string, closed = false) => {
    const query = new URLSearchParams({ today })
    if (closed) query.set('closed', 'true')
    return request<{ department: string | null; projects: ProjectWorkload[] }>(`/team/projects?${query}`)
  },
  /** Every task the department's people are responsible for: open ones, and those completed in the last two weeks. */
  tasks: () => request<TaskItem[]>('/team/tasks'),
  /**
   * Moves a task one of the manager's people is responsible for to a day (null: none) and a level (null: none), for
   * a reason the person is told and that stays in the task's history. A taken level pushes the others down.
   */
  reschedule: (taskId: string, change: Reschedule) =>
    request<TaskItem>(`/team/tasks/${taskId}/schedule`, { method: 'PUT', body: JSON.stringify(change) }),
  /**
   * Takes open tasks from whoever holds them and gives them to a colleague, with a message (optional). Their creators
   * stay the same; both people are told by email.
   */
  reassignHeld: (taskIds: string[], assigneeId: string, note: string) =>
    request<TaskItem[]>('/team/tasks/reassign', {
      method: 'POST',
      body: JSON.stringify({ taskIds, assigneeId, note: note.trim() || null }),
    }),
  /**
   * The tasks a person is responsible for in the department, in full, for reading: open ones and those completed in
   * the last 30 days. Also for someone who has moved to another department, for what they did in this one.
   */
  memberTasks: (userId: string) => request<TaskItem[]>(`/team/members/${userId}/tasks`),
  /** The department's completed tasks, 50 at a time, newest first; `before` is the previous page's `next`. */
  archive: (department: string | null, options: { before?: string | null; person?: string | null; search?: string }) => {
    const query = new URLSearchParams()
    if (department) query.set('department', department)
    if (options.before) query.set('before', options.before)
    if (options.person) query.set('person', options.person)
    if (options.search?.trim()) query.set('search', options.search.trim())
    return request<TaskArchivePage>(`/team/archive?${query}`)
  },
  /** Whose work the archive holds: the department's people, and those who have since moved. */
  archivePeople: (department: string | null) =>
    request<ArchivePerson[]>(`/team/archive/people${department ? `?${new URLSearchParams({ department })}` : ''}`),
}
