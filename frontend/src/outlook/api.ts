import type { UserAbsence } from '../api/users'
// The pane talks to Taskel with a personal API token, like the macro. A cookie session would not do: inside
// Outlook on the web the pane is a third-party frame, where browsers do not send Taskel's cookie.

import type { OutlookEmail } from './office'

const TOKEN_KEY = 'taskel.outlook.token'

export function savedToken(): string | null {
  try {
    return localStorage.getItem(TOKEN_KEY)
  } catch {
    return null
  }
}

export function saveToken(token: string | null) {
  try {
    if (token) localStorage.setItem(TOKEN_KEY, token)
    else localStorage.removeItem(TOKEN_KEY)
  } catch {
    // Storage blocked: the token then lasts until the pane closes.
  }
}

export class PaneError extends Error {
  readonly status: number
  /** The token expired: it works again once extended in Taskel, so it is worth keeping. */
  readonly expired: boolean
  constructor(status: number, message: string, expired = false) {
    super(message)
    this.status = status
    this.expired = expired
  }
}

async function call<T>(token: string, path: string, init: RequestInit = {}): Promise<T> {
  let res: Response
  try {
    res = await fetch(`/api${path}`, {
      ...init,
      credentials: 'omit',
      headers: { Accept: 'application/json', Authorization: `Bearer ${token}`, ...(init.headers ?? {}) },
    })
  } catch {
    throw new PaneError(0, 'Taskel nu răspunde. Verifică legătura la rețea.')
  }
  if (res.status === 401) throw await tokenError(res)
  if (!res.ok) throw new PaneError(res.status, await problemText(res))
  return (res.status === 204 ? undefined : await res.json()) as T
}

async function tokenError(res: Response): Promise<PaneError> {
  const problem = (await res.json().catch(() => null)) as { code?: string } | null
  return problem?.code === 'token_expired'
    ? new PaneError(401, 'Token-ul a expirat. Prelungește-l în Taskel, la Integrări, apoi încearcă din nou.', true)
    : new PaneError(401, 'Token-ul nu este valabil sau a fost revocat. Creează altul în Taskel, la Integrări.')
}

async function problemText(res: Response): Promise<string> {
  try {
    const problem = await res.json()
    const messages = Object.values((problem.errors ?? {}) as Record<string, string[]>).flat()
    if (messages.length > 0) return messages.join(' ')
    if (typeof problem.title === 'string') return problem.title
  } catch {
    // Not JSON.
  }
  return `Taskel a răspuns cu o eroare (${res.status}).`
}

export interface Me {
  id: string
  email: string
  displayName: string
}

export interface Person {
  id: string
  email: string
  displayName: string
  /** The last day of their leave, while they are on leave. */
  awayUntil?: string | null
}

export interface Group {
  id: string
  name: string
  memberCount: number
}

/** An active project the user can see; those they are in can take the email's tasks. */
export interface PaneProject {
  id: string
  name: string
  isMember: boolean
}

/** A project's people and groups: the only ones its tasks go to. */
export interface PaneProjectPeople {
  id: string
  people: Person[]
  groups: { id: string }[]
}

export const paneApi = {
  me: (token: string) => call<Me>(token, '/auth/me'),
  /** When the token expires; null when it never does. */
  tokenExpiry: (token: string) =>
    call<{ expiresAt: string | null }>(token, '/auth/token').then((t) => t.expiresAt),
  /** Up to 20 people whose name or email contains the text. */
  searchPeople: (token: string, text: string) => call<Person[]>(token, `/users?search=${encodeURIComponent(text)}`),
  /** Whether someone is on leave, and where a task given to them now goes. */
  absence: (token: string, userId: string, projectId: string | null) =>
    call<UserAbsence>(token, `/users/${userId}/absence${projectId ? `?projectId=${projectId}` : ''}`),
  groups: (token: string) => call<Group[]>(token, '/groups'),
  projects: (token: string) => call<PaneProject[]>(token, '/projects?status=active'),
  project: (token: string, id: string) => call<PaneProjectPeople>(token, `/projects/${id}`),
  limits: (token: string) =>
    call<{ maxFileSizeBytes: number; maxFilesPerTask: number }>(token, '/attachments/limits').catch(() => null),
  distribute: (
    token: string,
    email: OutlookEmail,
    recipients: string[],
    instructions: string,
    dueDate: string | null,
    projectId: string | null,
  ) =>
    call<{ taskIds: string[] }>(token, '/tasks/from-email/distribute', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        subject: email.subject,
        sender: email.sender,
        senderEmail: email.senderEmail,
        body: email.body,
        importance: email.importance,
        receivedAt: email.receivedAt,
        messageId: email.messageId,
        recipients,
        instructions: instructions || null,
        dueDate,
        projectId,
      }),
    }),
  upload: (token: string, taskId: string, file: File) => {
    const form = new FormData()
    form.append('file', file)
    return call<unknown>(token, `/tasks/${taskId}/attachments`, { method: 'POST', body: form })
  },
}
