import { request } from './client'
import type { UserRole } from './auth'
import type { ProjectStatus } from './projects'
import type { UserSummary } from './users'

/** An account as the administrator sees it. */
export interface AdminUser {
  id: string
  email: string
  displayName: string
  role: UserRole
  isAdmin: boolean
  department: string | null
  isDirectoryAccount: boolean
  isKeycloakAccount: boolean
  /** True when they are an administrator by the server's configuration, which cannot be changed here. */
  adminIsFixed: boolean
  /** When the person left the organization; null while they are in it. */
  leftAt: string | null
  /** The Proiecte role as given to the account; managers have it anyway. */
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

export interface BackupPlan {
  /** The daily copy's time in Romania, "02:00". */
  time: string
  keepDaily: number
  keepWeekly: number
  keepMonthly: number
}

export interface BackupCopy {
  name: string
  at: string
  /** Asked for by an administrator. */
  manual: boolean
  databaseBytes: number
  files: number
  fileBytes: number
  /** Files that were not on the server either. */
  missingFiles: number
}

export type BackupProblem = 'relative-folder' | 'folder' | 'tools' | 'dump' | 'verify' | 'other'

/** Which disk: with the attached files, with the copies, or one with both. */
export type DiskKind = 'files' | 'backups' | 'both'

export interface DiskState {
  kind: DiskKind
  freeBytes: number
  totalBytes: number
  isLow: boolean
}

export interface BackupWarnings {
  /** No good copy in the last two days, though copies are to be made. */
  stale: boolean
  /** Null when no copy was ever made. */
  lastGoodAt: string | null
  lowDisks: DiskState[]
}

export interface Backups {
  /** From the server's configuration; null when no copies are made. */
  folder: string | null
  problem: BackupProblem | null
  running: boolean
  plan: BackupPlan
  defaultPlan: BackupPlan
  nextAt: string | null
  /** The last failure, if no copy was made since. `detail` is in the server's words. */
  lastFailure: { at: string; problem: BackupProblem; detail: string } | null
  /** Empty right after the server started. */
  disks: DiskState[]
  /** Newest first. */
  copies: BackupCopy[]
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

/** A project as the administrators see it: who answers for it, and nothing of its tasks. */
export interface AdminProject {
  id: string
  name: string
  status: ProjectStatus
  /** Null when the lead left the organization. */
  lead: UserSummary | null
  createdBy: UserSummary | null
  startDate: string | null
  endDate: string | null
  memberCount: number
  groupCount: number
}

/** How many tasks wait in a department's „De realocat”. */
export interface WaitingDepartment {
  /** Null: of people who had no department. */
  department: string | null
  count: number
  /** Whether the department has a manager, who sees them too. */
  hasManager: boolean
}

export const adminApi = {
  projects: () => request<AdminProject[]>('/admin/projects'),
  /** Whoever led it until now stays in the project as a member. */
  changeLead: (projectId: string, leadId: string) =>
    request<AdminProject>(`/admin/projects/${projectId}/lead`, { method: 'PUT', body: JSON.stringify({ leadId }) }),
  /** The departments where something waits to be reassigned. */
  waitingDepartments: () => request<WaitingDepartment[]>('/admin/reassign/departments'),
  backups: () => request<Backups>('/admin/backups'),
  backupWarnings: () => request<BackupWarnings>('/admin/backups/warnings'),
  /** Starts a copy, which is made in the background. */
  startBackup: () => request<Backups>('/admin/backups', { method: 'POST' }),
  saveBackupPlan: (plan: BackupPlan) => request<Backups>('/admin/backups/plan', { method: 'PUT', body: JSON.stringify(plan) }),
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
  /** `canManageProjects` and `isAdmin` left out stay as they are. */
  updateUser: (
    id: string,
    change: { role: UserRole; department: string | null; canManageProjects?: boolean; isAdmin?: boolean },
  ) =>
    request<AdminUser>(`/admin/users/${id}`, { method: 'PUT', body: JSON.stringify(change) }),
  /** The person left the organization: no more sign-in, their open tasks go to their department's manager. */
  leave: (id: string) => request<AdminUser>(`/admin/users/${id}/leave`, { method: 'POST' }),
  /** Brings back someone who left. */
  reactivate: (id: string) => request<AdminUser>(`/admin/users/${id}/reactivate`, { method: 'POST' }),
}
