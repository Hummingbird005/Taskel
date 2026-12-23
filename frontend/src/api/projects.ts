import { API_BASE, request } from './client'
import { uploadFile, type Attachment } from './attachments'
import type { GroupSummary } from './groups'
import type { UserSummary } from './users'

export type ProjectStatus = 'active' | 'closed'

/** A project as shown on a task. */
export interface ProjectSummary {
  id: string
  name: string
  status: ProjectStatus
}

/** A project in the list. */
export interface ProjectListItem {
  id: string
  name: string
  description: string | null
  status: ProjectStatus
  /** Null when the lead left the organization. */
  lead: UserSummary | null
  startDate: string | null
  endDate: string | null
  memberCount: number
  groupCount: number
  /** The signed-in user is in it: as its lead, by name, or through one of its groups. */
  isMember: boolean
  /** The signed-in user may edit it, change its people, close or delete it. */
  canManage: boolean
}

/** A project with its people. */
export interface ProjectDetail extends Omit<ProjectListItem, 'memberCount' | 'groupCount'> {
  members: UserSummary[]
  groups: GroupSummary[]
  /** Everyone in it as it is now: the lead, the members and the members of its groups. */
  peopleCount: number
  createdBy: UserSummary | null
  createdAt: string
  closedAt: string | null
  /** Everyone in it as it is now, by name: the people its tasks can be given to. */
  people: UserSummary[]
  /**
   * After a change: how many open tasks the people taken out of the project left behind, now in „De realocat”; after
   * replacing someone, how many tasks went to the new person.
   */
  tasksMoved: number
  /** Its milestones by due date (those without one last), with their progress. */
  milestones: MilestoneProgress[]
}

/** The milestone a task is linked to. */
export interface MilestoneSummary {
  id: string
  name: string
  dueDate: string | null
}

/** A milestone with the progress of its tasks, as far as the user sees the project. */
export interface MilestoneProgress extends MilestoneSummary {
  open: number
  completed: number
  overdue: number
  /** Completed out of all its tasks, 0–100. */
  progress: number
  /** Late: its due date passed with tasks open; done: it has tasks and all are completed. */
  state: 'open' | 'late' | 'done'
}

export interface SaveProject {
  name: string
  description: string | null
  leadId: string | null
  startDate: string | null
  endDate: string | null
  memberIds: string[]
  groupIds: string[]
}

export type ProjectFilter = 'active' | 'closed' | 'all'

/** A document of the whole project, not of one of its tasks. */
export interface ProjectFile extends Attachment {
  /** Whether the user may remove it: whoever added it, or whoever manages the project. */
  canDelete: boolean
}

export interface ProjectFiles {
  files: ProjectFile[]
  /** Whether the user may add files: the project's people and whoever manages it, while it is active. */
  canAdd: boolean
  maxFiles: number
}

export const projectFilesApi = {
  list: (projectId: string) => request<ProjectFiles>(`/projects/${projectId}/files`),
  downloadUrl: (projectId: string, id: string) => `${API_BASE}/projects/${projectId}/files/${id}`,
  upload: (projectId: string, file: File, onProgress?: (fraction: number) => void) =>
    uploadFile<ProjectFile>(`${API_BASE}/projects/${projectId}/files`, file, onProgress),
  remove: (projectId: string, id: string) => request<void>(`/projects/${projectId}/files/${id}`, { method: 'DELETE' }),
}

export const projectsApi = {
  list: (status: ProjectFilter = 'all') => request<ProjectListItem[]>(`/projects?status=${status}`),
  get: (id: string) => request<ProjectDetail>(`/projects/${id}`),
  /** The project's report to download: its tasks (and, in Excel, its milestones), as far as the user sees them. */
  exportUrl: (id: string, format: 'xlsx' | 'csv') => `${API_BASE}/projects/${id}/export?format=${format}`,
  create: (project: SaveProject) => request<ProjectDetail>('/projects', { method: 'POST', body: JSON.stringify(project) }),
  update: (id: string, project: SaveProject) =>
    request<ProjectDetail>(`/projects/${id}`, { method: 'PUT', body: JSON.stringify(project) }),
  close: (id: string) => request<ProjectDetail>(`/projects/${id}/close`, { method: 'POST' }),
  reopen: (id: string) => request<ProjectDetail>(`/projects/${id}/reopen`, { method: 'POST' }),
  remove: (id: string) => request<void>(`/projects/${id}`, { method: 'DELETE' }),
  addMilestone: (id: string, milestone: { name: string; dueDate: string | null }) =>
    request<ProjectDetail>(`/projects/${id}/milestones`, { method: 'POST', body: JSON.stringify(milestone) }),
  updateMilestone: (id: string, milestoneId: string, milestone: { name: string; dueDate: string | null }) =>
    request<ProjectDetail>(`/projects/${id}/milestones/${milestoneId}`, { method: 'PUT', body: JSON.stringify(milestone) }),
  /** Its tasks stay in the project, without a milestone. */
  deleteMilestone: (id: string, milestoneId: string) => request<ProjectDetail>(`/projects/${id}/milestones/${milestoneId}`, { method: 'DELETE' }),
  /** The new person takes the other's place and everything they hold and created in the project that is still open. */
  replace: (id: string, fromId: string, toId: string, note: string | null) =>
    request<ProjectDetail>(`/projects/${id}/replace`, { method: 'POST', body: JSON.stringify({ fromId, toId, note }) }),
}
