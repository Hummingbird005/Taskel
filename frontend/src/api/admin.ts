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

export interface TokenSettings {
  /** For how many months an API token works; null when tokens never expire. */
  validMonths: number | null
  defaultValidMonths: number
  maxValidMonths: number
}

export interface AuditSettings {
  /** For how many months the audit log is kept; null when nothing is ever deleted. */
  keepMonths: number | null
  defaultKeepMonths: number
  maxKeepMonths: number
}

/** A notification that was given up: who it was for and why, never what it says. */
export interface FailedEmail {
  id: number
  name: string
  email: string
  createdAt: string
  failedAt: string
  /** In the mail server's words; null when it was never tried. */
  reason: string | null
}

export interface OutgoingEmails {
  /** Notifications are on and a mail server is set. */
  sending: boolean
  waiting: number
  /** Some have waited for over an hour because the mail server does not work. */
  stuck: boolean
  /** What the mail server last said about those that wait. */
  lastError: string | null
  /** How many were given up in the last week. */
  failed: number
  /** How many of those because the mail server did not work. */
  failedByServer: number
  /** The latest of them. */
  failedEmails: FailedEmail[]
}

export const adminApi = {
  outgoingEmails: () => request<OutgoingEmails>('/admin/outgoing-emails'),
  /** `ids` null: all that were given up, and those that wait are tried now. */
  retryEmails: (ids: number[] | null) =>
    request<OutgoingEmails>('/admin/outgoing-emails/retry', { method: 'POST', body: JSON.stringify({ ids }) }),
  /** `ids` null: all that were given up. */
  discardEmails: (ids: number[] | null) =>
    request<OutgoingEmails>('/admin/outgoing-emails/discard', { method: 'POST', body: JSON.stringify({ ids }) }),
  tokenSettings: () => request<TokenSettings>('/admin/settings/tokens'),
  saveTokenSettings: (validMonths: number | null) =>
    request<TokenSettings>('/admin/settings/tokens', { method: 'PUT', body: JSON.stringify({ validMonths }) }),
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
