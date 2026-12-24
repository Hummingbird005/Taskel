import { download, request } from './client'

export interface AuditChange {
  label: string
  from: string | null
  to: string | null
  /** For a secret, only that it was changed or removed, in words. */
  secret: string | null
}

/** An entry of the audit log. The server gives the words, the same as in its export. */
export interface AuditEntry {
  id: number
  at: string
  actor: 'system' | 'person' | 'anonymous'
  actorName: string
  action: string
  actionText: string
  result: 'succeeded' | 'failed' | 'refused'
  resultText: string
  reason: string | null
  via: string | null
  target: string | null
  changes: AuditChange[]
  ipAddress: string | null
}

export interface AuditPage {
  entries: AuditEntry[]
  /** Pass as `before` for the next page; null on the last one. */
  next: number | null
  /** How many entries match in all; only on the first page. */
  total: number | null
}

export interface AuditOptions {
  actions: { group: string; actions: { action: string; text: string }[] }[]
  people: { id: string; displayName: string; email: string; hasLeft: boolean }[]
}

/** Empty strings mean "any". Days are YYYY-MM-DD, in the browser's time zone. */
export interface AuditFilter {
  person: string
  action: string
  result: '' | 'succeeded' | 'unsuccessful'
  from: string
  to: string
  search: string
}

function query(filter: AuditFilter, extra: Record<string, string> = {}): string {
  const params = new URLSearchParams({ timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, ...extra })
  for (const [name, value] of Object.entries(filter)) if (value) params.set(name, value)
  return params.toString()
}

export const auditApi = {
  options: () => request<AuditOptions>('/admin/audit/options'),
  list: (filter: AuditFilter, before?: number) =>
    request<AuditPage>(`/admin/audit?${query(filter, before === undefined ? {} : { before: String(before) })}`),
  /** Every entry that matches, as a file. The export is itself recorded in the log. */
  export: (filter: AuditFilter, format: 'xlsx' | 'csv') =>
    download(`/admin/audit/export?${query(filter, { format })}`, `jurnal.${format}`),
}
