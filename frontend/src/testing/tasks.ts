/** What the tests are written with: people, tasks, and a server that answers as told. */
import { vi } from 'vitest'
import type { TaskItem, TaskMessage } from '../api/tasks'
import type { UserSummary } from '../api/users'

export const person = (id: string, displayName: string): UserSummary => ({ id, displayName, email: `${id}@firma.ro` })

export const ana = person('ana', 'Ana Pop')
export const dan = person('dan', 'Dan Rus')
export const maria = person('maria', 'Maria Ionescu')
export const sales = { id: 'g1', name: 'Vânzări', kind: 'app' as const }

/** An open task Ana wrote for herself, as she sees it, with what the test changes. */
export function aTask(changes: Partial<TaskItem> = {}): TaskItem {
  return {
    id: 't1',
    title: 'Ofertă',
    description: null,
    isCompleted: false,
    startDate: null,
    dueDate: null,
    priority: 'medium',
    priorityLevel: null,
    tags: [],
    createdAt: '2026-03-02T08:00:00Z',
    version: 1,
    sourceEmailAddress: null,
    completionResponse: null,
    completedAt: null,
    state: 'open',
    waitingReason: null,
    waitingSince: null,
    createdBy: ana,
    assignee: null,
    group: null,
    project: null,
    milestone: null,
    forwards: [],
    attachments: [],
    access: 'creator',
    instructions: null,
    replyTo: null,
    returnsTo: null,
    distributedFrom: null,
    distributions: null,
    answersTo: null,
    ...changes,
  }
}

let messages = 0
export const aMessage = (changes: Partial<TaskMessage>): TaskMessage => ({
  id: `m${++messages}`,
  kind: 'note',
  author: ana,
  text: null,
  at: '2026-03-03T08:00:00Z',
  related: null,
  attachments: null,
  ...changes,
})

export interface Call {
  method: string
  path: string
  body: unknown
}

/** An answer of the server: a status and what it carries. */
export type Answer = [status: number, body?: unknown]

export const problem = (status: number, title: string, more: object = {}): Answer => [status, { status, title, ...more }]
export const changedMeanwhile = problem(409, 'This was changed by someone else.', { type: 'changed-meanwhile' })

/**
 * Stands in for the server: answers each request with `answer`, and returns the list of requests made. One nobody
 * expected fails the test instead of looking like a lost connection.
 */
export function serve(answer: (call: Call) => Answer | undefined): Call[] {
  const calls: Call[] = []
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const call = { method: init?.method ?? 'GET', path: url.replace(/^\/api/, ''), body: init?.body ? JSON.parse(String(init.body)) : null }
    calls.push(call)
    const [status, body] = answer(call) ?? problem(599, `Unexpected request: ${call.method} ${call.path}`)
    return new Response(body === undefined ? null : JSON.stringify(body), { status })
  })
  return calls
}
