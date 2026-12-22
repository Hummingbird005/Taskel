import { request } from './client'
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

export const projectsApi = {
  list: (status: ProjectFilter = 'all') => request<ProjectListItem[]>(`/projects?status=${status}`),
  get: (id: string) => request<ProjectDetail>(`/projects/${id}`),
  create: (project: SaveProject) => request<ProjectDetail>('/projects', { method: 'POST', body: JSON.stringify(project) }),
  update: (id: string, project: SaveProject) =>
    request<ProjectDetail>(`/projects/${id}`, { method: 'PUT', body: JSON.stringify(project) }),
  close: (id: string) => request<ProjectDetail>(`/projects/${id}/close`, { method: 'POST' }),
  reopen: (id: string) => request<ProjectDetail>(`/projects/${id}/reopen`, { method: 'POST' }),
  remove: (id: string) => request<void>(`/projects/${id}`, { method: 'DELETE' }),
}
