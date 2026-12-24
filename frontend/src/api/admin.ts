import { request } from './client'
import type { UserRole } from './auth'

/** An account as the administrator sees it. */
export interface AdminUser {
  id: string
  email: string
  displayName: string
  role: UserRole
  department: string | null
  isDirectoryAccount: boolean
  isKeycloakAccount: boolean
  /** True when the role comes from the server's configuration and cannot be changed here. */
  roleIsFixed: boolean
  /** When the person left the organization; null while they are in it. */
  leftAt: string | null
  /** The Proiecte role as given to the account; managers and administrators have it anyway. */
  canManageProjects: boolean
}

export interface AttachmentSettings {
  /** Largest file accepted, in megabytes. */
  maxFileSizeMb: number
  /** The server's configured default, used until an administrator sets a value. */
  defaultMaxFileSizeMb: number
  /** The largest value that can be set here. */
  maxConfigurableMb: number
}

export interface AuditSettings {
  /** For how many months the audit log is kept; null when nothing is ever deleted. */
  keepMonths: number | null
  defaultKeepMonths: number
  maxKeepMonths: number
}

export const adminApi = {
  auditSettings: () => request<AuditSettings>('/admin/settings/audit'),
  saveAuditSettings: (keepMonths: number | null) =>
    request<AuditSettings>('/admin/settings/audit', { method: 'PUT', body: JSON.stringify({ keepMonths }) }),
  attachmentSettings: () => request<AttachmentSettings>('/admin/settings/attachments'),
  saveAttachmentSettings: (maxFileSizeMb: number) =>
    request<AttachmentSettings>('/admin/settings/attachments', { method: 'PUT', body: JSON.stringify({ maxFileSizeMb }) }),
  users: () => request<AdminUser[]>('/admin/users'),
  /** `canManageProjects` left out keeps the Proiecte role as it is. */
  updateUser: (id: string, role: UserRole, department: string | null, canManageProjects?: boolean) =>
    request<AdminUser>(`/admin/users/${id}`, { method: 'PUT', body: JSON.stringify({ role, department, canManageProjects }) }),
  /** The person left the organization: no more sign-in, their open tasks go to their department's manager. */
  leave: (id: string) => request<AdminUser>(`/admin/users/${id}/leave`, { method: 'POST' }),
  /** Brings back someone who left. */
  reactivate: (id: string) => request<AdminUser>(`/admin/users/${id}/reactivate`, { method: 'POST' }),
}
