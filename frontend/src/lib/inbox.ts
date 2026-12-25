import type { InboxActivity, TaskItem } from '../api/tasks'
import { isOverdue } from './taskViews'
import { emailSender } from './thread'

/** How the task lists are shown: the classic list, or an inbox with a reading pane, as a mail program. */
export type TaskViewMode = 'list' | 'inbox'

const VIEW_MODE_KEY = 'taskel.taskView'

/** The mode the user chose last; the list when they never chose, or storage is not available. */
export function loadViewMode(): TaskViewMode {
  try {
    return localStorage.getItem(VIEW_MODE_KEY) === 'inbox' ? 'inbox' : 'list'
  } catch {
    return 'list'
  }
}

export function saveViewMode(mode: TaskViewMode) {
  try {
    if (mode === 'list') localStorage.removeItem(VIEW_MODE_KEY)
    else localStorage.setItem(VIEW_MODE_KEY, mode)
  } catch {
    // Not remembered: the choice holds until the page is reloaded.
  }
}

/** Filters of the inbox, above the list. */
export type InboxFilter = 'all' | 'overdue' | 'unread' | 'reply'

export const isUnread = (task: TaskItem) => task.inbox?.unread === true

/** When anyone last did something on the task: what the inbox is sorted by. */
export const lastActivityAt = (task: TaskItem) => task.inbox?.lastActivityAt ?? task.completedAt ?? task.createdAt

/** The email the task came from, with its sender, or null for a task written in Taskel. */
export function emailOrigin(task: TaskItem): { name: string; email?: string } | null {
  const email = emailSender(task)
  return email ? { name: email.from.name, email: email.from.email } : null
}

/**
 * An email that waits for an answer from the reader: still open, and theirs to answer, as the creator or the person
 * it was given to.
 */
export const needsReply = (task: TaskItem) =>
  !task.isCompleted && Boolean(task.sourceEmailAddress) && (task.access === 'creator' || task.access === 'assignee')

export function matchesFilter(task: TaskItem, filter: InboxFilter, today: string): boolean {
  if (filter === 'overdue') return isOverdue(task, today)
  if (filter === 'unread') return isUnread(task)
  if (filter === 'reply') return needsReply(task)
  return true
}

/** Most overdue first: the oldest due date leads. */
export const byDueDate = (a: TaskItem, b: TaskItem) => (a.dueDate ?? '').localeCompare(b.dueDate ?? '') || byActivity(a, b)

/** Newest activity first, as a mail program lists its messages. */
export const byActivity = (a: TaskItem, b: TaskItem) => lastActivityAt(b).localeCompare(lastActivityAt(a))

const MESSAGE_VERB: Record<string, string> = {
  note: 'a scris',
  distributed: 'a distribuit',
  answered: 'a răspuns',
  allAnswered: 'Toți au răspuns',
  sentBack: 'a trimis înapoi',
  closed: 'a închis o copie',
  dueDateChanged: 'a mutat termenul',
  rescheduled: 'a mutat task-ul',
  replied: 'a răspuns',
}

/** What happened, as a short phrase after the name: "a redirecționat", "a finalizat". */
function verbOf(activity: InboxActivity): string {
  switch (activity.kind) {
    case 'created':
      return 'a creat task-ul'
    case 'forwarded':
      return 'a redirecționat'
    case 'onLeave':
      return 'e în concediu, task-ul a ajuns la înlocuitor'
    case 'handedOver':
      return 'a predat task-ul înlocuitorului'
    case 'returned':
      return 'a trimis înapoi'
    case 'completed':
      return 'a finalizat'
    case 'waiting':
      return 'a pus în așteptare'
    default:
      return MESSAGE_VERB[activity.messageKind ?? 'note'] ?? 'a scris'
  }
}

/**
 * The line under the subject, as a mail program shows the start of the message: who did the last thing and what
 * they wrote. A task that only came in shows its email or message.
 */
export function snippetOf(task: TaskItem, currentUserId: string): { who: string | null; text: string } {
  const latest = task.inbox?.latest
  const body = (text: string | null | undefined) => (text ?? '').replace(/\s+/g, ' ').trim()
  if (!latest || latest.kind === 'created') {
    const email = emailSender(task)
    const text = body(email ? email.body : task.description) || body(task.instructions)
    return { who: null, text: text || 'Fără mesaj' }
  }
  const who = latest.author ? (latest.author.id === currentUserId && latest.kind !== 'onLeave' ? 'Tu' : latest.author.displayName) : null
  const text = body(latest.text)
  const verb = verbOf(latest)
  if (!who) return { who: null, text: text ? `${verb}: ${text}` : verb }
  if (latest.kind === 'message' && (latest.messageKind === 'note' || latest.messageKind === 'replied') && text) {
    return { who, text }
  }
  return { who, text: text ? `${verb}: ${text}` : verb }
}

/** Who the row is from, as a mail program names the sender: the email's sender, or the person who gave the task. */
export function senderOf(
  task: TaskItem,
  currentUserId: string,
  currentUserName = 'Eu',
): { name: string; id?: string; email?: string; avatarName?: string } {
  const email = emailOrigin(task)
  if (email) return email
  if (task.access === 'creator') {
    // The reader's own task: name who has it, or the reader.
    if (task.assignee && task.assignee.id !== currentUserId) return { name: `Către ${task.assignee.displayName}`, id: task.assignee.id }
    if (task.group) return { name: `Către ${task.group.name}` }
    return { name: 'Eu', id: currentUserId, avatarName: currentUserName }
  }
  return { name: task.createdBy.displayName, id: task.createdBy.id, email: task.createdBy.email }
}

/** When the row was last active: "10:24" today, "ieri", "Lun" this week, "12 dec." before. */
export function inboxTime(iso: string, now: Date = new Date()): string {
  const at = new Date(iso)
  if (at.toDateString() === now.toDateString()) return at.toLocaleTimeString('ro-RO', { hour: '2-digit', minute: '2-digit' })
  const yesterday = new Date(now)
  yesterday.setDate(now.getDate() - 1)
  if (at.toDateString() === yesterday.toDateString()) return 'ieri'
  const days = (now.getTime() - at.getTime()) / 86_400_000
  if (days < 6) {
    const weekday = at.toLocaleDateString('ro-RO', { weekday: 'short' }).replace('.', '')
    return weekday.charAt(0).toUpperCase() + weekday.slice(1)
  }
  return at.toLocaleDateString('ro-RO', at.getFullYear() === now.getFullYear() ? { day: 'numeric', month: 'short' } : { day: 'numeric', month: 'short', year: 'numeric' })
}
