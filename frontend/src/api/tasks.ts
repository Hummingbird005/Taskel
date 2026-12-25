import { request } from './client'
import type { MilestoneSummary, ProjectSummary } from './projects'
import type { Attachment } from './attachments'
import type { GroupSummary } from './groups'
import type { UserSummary } from './users'

export type TaskPriority = 'low' | 'medium' | 'high'

/**
 * What the signed-in user may do with a task: its creator everything; its assignee edit, complete
 * and forward; a member of the group it waits on take it; a viewer only read it.
 */
export type TaskAccess = 'creator' | 'assignee' | 'group' | 'viewer'

/** Where a task stands. A task on hold (`waiting`) is still open work, with a reason. */
export type TaskState = 'open' | 'waiting' | 'completed'

/** One time a task was passed on. */
export interface TaskForward {
  from: UserSummary
  toUser: UserSummary | null
  toGroup: GroupSummary | null
  /** For a return, the resolution of whoever completed the task. */
  note: string | null
  at: string
  /** The task coming back to someone who asked for it back, rather than being passed on. */
  isReturn: boolean
  /** The sender asked for the task back and has not had it back yet. */
  returnPending: boolean
  /** The sender was on leave when the task was given to them, so it went to their substitute. */
  onLeave: boolean
  /** The sender gave the task to their substitute themselves, because of a leave. */
  handedOver: boolean
}

/** One copy of a distributed task: who has it, where it stands, and their answer. */
export interface Distribution {
  taskId: string
  assignee: UserSummary | null
  group: GroupSummary | null
  state: TaskState
  dueDate: string | null
  /** What they answered when they completed their copy. */
  answer: string | null
  completedAt: string | null
}

/** What a message in a task's conversation records. */
export type TaskMessageKind = 'note' | 'distributed' | 'answered' | 'allAnswered' | 'sentBack' | 'closed' | 'dueDateChanged' | 'rescheduled' | 'replied' | 'reassigned' | 'creatorChanged'

/** One entry in a task's conversation. */
export interface TaskMessage {
  id: string
  kind: TaskMessageKind
  /** Null for what Taskel itself records. */
  author: UserSummary | null
  text: string | null
  at: string
  /** On a distributed task: the copy the message concerns, and who has it. */
  related: { taskId: string; recipient: string } | null
  /** Files that came with an answer, as listed on the task being read. */
  attachments: Attachment[] | null
  /** For an answer sent by email without completing the task: the address it went to. */
  sentTo?: string | null
}

/** Who a task goes to: a user, a group, or nobody else (both null). */
export interface TaskTarget {
  assigneeId: string | null
  groupId: string | null
}

/** How a task left the person who held it. */
export interface Takeover {
  from: UserSummary
  at: string
  how: 'reassigned' | 'projectReplacement' | 'byManager'
}

export interface TaskItem {
  id: string
  title: string
  description?: string | null
  isCompleted: boolean
  /**
   * First day of the period the task is worked on (YYYY-MM-DD), or null. With the due date it
   * forms the task's interval; a task without it falls on its due date alone.
   */
  startDate: string | null
  /** Calendar date as YYYY-MM-DD, or null when the task has no due date. */
  dueDate: string | null
  priority: TaskPriority
  /**
   * Order within the day, 1 first, up to 20; null for none. One person has one open task per level on a day: a
   * level already taken pushes the others down.
   */
  priorityLevel: number | null
  tags: string[]
  createdAt: string
  /** Changes with every change of the task; sent back with an edit, so an edit of an old copy is refused. */
  version: number
  /**
   * Sender of the email this task came from. When set, the task can only be completed with a
   * response, which Taskel emails to this address.
   */
  sourceEmailAddress: string | null
  /** The response written when the task was completed. */
  completionResponse: string | null
  completedAt: string | null
  state: TaskState
  /** What the task waits for, while it is on hold. */
  waitingReason: string | null
  waitingSince: string | null
  /** Who created the task. Only they can delete or reassign it. */
  createdBy: UserSummary
  /** Who the task is assigned to, when that is someone other than its creator. */
  assignee: UserSummary | null
  /** The group the task was given to. Without an assignee it is waiting for a member to take it. */
  group: GroupSummary | null
  /** The project the task is part of. Its people read it; only they and its groups get it. */
  project?: ProjectSummary | null
  /** The milestone of its project it belongs to. */
  milestone?: MilestoneSummary | null
  /**
   * Who held the task before a manager gave it to someone else: from De realocat, or by replacing them in its
   * project. Stays once the task is done.
   */
  takenOver?: Takeover | null
  /** Each time the task was forwarded, oldest first. */
  forwards: TaskForward[]
  /** Files attached to the task, oldest first. */
  attachments: Attachment[]
  access: TaskAccess
  /** Guidance from whoever sent the task, e.g. when an email was given to several people from Outlook. */
  instructions: string | null
  /**
   * For the person asking: where the completion message of this email task is emailed (the email's
   * sender when the creator completes it, otherwise the creator). Null when nothing is emailed.
   */
  replyTo: string | null
  /** For the person asking: who the task goes back to when they complete it, instead of being completed. */
  returnsTo: UserSummary | null
  /** For a copy of a distributed task: the task it came from. */
  distributedFrom: { id: string; title: string } | null
  /** For a distributed task: its copies, one per person or group, oldest first. Null when it has none. */
  distributions: Distribution[] | null
  /** For the person asking, on a copy they have: who their answer goes to. */
  answersTo: UserSummary | null
  /** For the person asking: read or not, and what last happened. Only the lists and a task's own read carry it. */
  inbox?: InboxState | null
}

/** What last happened on a task, as the inbox shows it under the subject. */
export interface InboxActivity {
  kind: 'created' | 'forwarded' | 'returned' | 'completed' | 'waiting' | 'message' | 'onLeave' | 'handedOver'
  /** For a message: which kind. */
  messageKind: TaskMessageKind | null
  /** Who did it; null for what Taskel itself recorded. */
  author: UserSummary | null
  /** The note, answer, reason or message that came with it. */
  text: string | null
  at: string
}

/** A task as the reader's inbox shows it. */
export interface InboxState {
  /** Someone else did something on the task since the reader last opened it, or they marked it unread. */
  unread: boolean
  /** When anyone last did something on the task. */
  lastActivityAt: string
  latest: InboxActivity | null
  /** When the reader last opened the task; null if never. */
  readAt: string | null
}

/** The editable fields of a task. */
export type TaskDraft = Pick<TaskItem, 'title' | 'startDate' | 'dueDate' | 'priority' | 'tags'> & {
  priorityLevel?: number | null
  description?: string | null
  /** User to assign the task to; null keeps it with its creator. Left out when not being changed. */
  assigneeId?: string | null
  /** Group to give the task to instead of a user. */
  groupId?: string | null
  /** The project the task is part of; null for none. Left out when not being changed. */
  projectId?: string | null
  /** The name of the task's current project, for showing it while the user may not choose it any more. */
  projectName?: string
  /** A milestone of that project; null for none. Left out when the form does not offer the choice. */
  milestoneId?: string | null
}

/** A page of completed tasks older than the task list's, newest first, and where the next page starts. */
export interface TaskArchivePage {
  tasks: TaskItem[]
  next: string | null
}

export const tasksApi = {
  /** Every open task, and those completed in the last 30 days; older ones are in the archive. */
  list: () => request<TaskItem[]>('/tasks'),
  /** One task, wherever it is: in the list or in the archive. */
  get: (id: string) => request<TaskItem>(`/tasks/${id}`),
  /** A page of the archive; `before` is the previous page's `next`, `search` matches title and description. */
  archive: (before: string | null, search: string) => {
    const query = new URLSearchParams()
    if (before) query.set('before', before)
    if (search.trim()) query.set('search', search.trim())
    const rest = query.toString()
    return request<TaskArchivePage>(`/tasks/archive${rest ? `?${rest}` : ''}`)
  },
  create: (draft: TaskDraft) => request<TaskItem>('/tasks', { method: 'POST', body: JSON.stringify(draft) }),
  update: (task: TaskItem) =>
    request<TaskItem>(`/tasks/${task.id}`, {
      method: 'PUT',
      body: JSON.stringify({
        title: task.title,
        description: task.description,
        isCompleted: task.isCompleted,
        startDate: task.startDate,
        dueDate: task.dueDate,
        priority: task.priority,
        priorityLevel: task.priorityLevel,
        tags: task.tags,
        version: task.version,
      }),
    }),
  /** Puts the task in a project or takes it out (null). Only the creator may do this. */
  setProject: (id: string, projectId: string | null, milestoneId: string | null = null) =>
    request<TaskItem>(`/tasks/${id}/project`, { method: 'PUT', body: JSON.stringify({ projectId, milestoneId }) }),
  /** Every task of a project the user may list: all of them for its people. */
  ofProject: (projectId: string) => request<TaskItem[]>(`/projects/${projectId}/tasks`),
  /** Assigns a task to a user or a group, or back to its creator. Only the creator may do this. */
  assign: (id: string, target: TaskTarget) =>
    request<TaskItem>(`/tasks/${id}/assignee`, { method: 'PUT', body: JSON.stringify(target) }),
  /** Passes a received task on to a user or a group. The sender can still read it afterwards. */
  /** Passes a received task on. With `returnToMe`, it comes back to the caller once completed. */
  forward: (id: string, target: TaskTarget, note: string | null, returnToMe: boolean) =>
    request<TaskItem>(`/tasks/${id}/forward`, { method: 'POST', body: JSON.stringify({ ...target, note, returnToMe }) }),
  /** Puts a task on hold. The reason is required. */
  wait: (id: string, reason: string) =>
    request<TaskItem>(`/tasks/${id}/wait`, { method: 'POST', body: JSON.stringify({ reason }) }),
  /** Takes a task off hold. */
  resume: (id: string) => request<TaskItem>(`/tasks/${id}/resume`, { method: 'POST' }),
  /** Takes a task that waits on one of the user's groups. */
  claim: (id: string) => request<TaskItem>(`/tasks/${id}/claim`, { method: 'POST' }),
  /** Hands a task taken from a group back to it. */
  release: (id: string) => request<TaskItem>(`/tasks/${id}/release`, { method: 'POST' }),
  /**
   * Completes a task. For email tasks the response is required and is emailed to the sender; for a copy it is the
   * answer. A distributed task with copies still open needs `closeDistributions`, which closes them too.
   */
  complete: (id: string, response: string | null, closeDistributions = false, attachmentIds: string[] = []) =>
    request<TaskItem>(`/tasks/${id}/complete`, {
      method: 'POST',
      body: JSON.stringify({ response, closeDistributions, attachmentIds }),
    }),
  /** Gives a copy of the task to each recipient (user ids, or "group:" and a group id); the task waits for them. */
  distribute: (id: string, recipients: string[], message: string | null, dueDate: string | null) =>
    request<TaskItem>(`/tasks/${id}/distribute`, { method: 'POST', body: JSON.stringify({ recipients, message, dueDate }) }),
  /** Reopens one answered copy with a message. Answers with the distributed task. */
  sendBack: (id: string, copyId: string, message: string) =>
    request<TaskItem>(`/tasks/${id}/distributions/${copyId}/send-back`, { method: 'POST', body: JSON.stringify({ message }) }),
  conversation: (id: string) => request<TaskMessage[]>(`/tasks/${id}/conversation`),
  /** Writes in the conversation; on a distributed task, to one copy's exchange when `relatedTaskId` is given. */
  postMessage: (id: string, text: string, relatedTaskId: string | null) =>
    request<TaskMessage>(`/tasks/${id}/messages`, { method: 'POST', body: JSON.stringify({ text, relatedTaskId }) }),
  /**
   * Sends an answer without completing the task, to where completing it would send one (the email reply, whoever
   * distributed or forwarded it, or whoever gave it). `attachmentIds` are files of the task sent with it.
   */
  reply: (id: string, response: string, attachmentIds: string[]) =>
    request<TaskMessage>(`/tasks/${id}/reply`, { method: 'POST', body: JSON.stringify({ response, attachmentIds }) }),
  remove: (id: string) => request<void>(`/tasks/${id}`, { method: 'DELETE' }),
  /** Marks the task read for the signed-in user, as opening it does. */
  markRead: (id: string) => request<void>(`/tasks/${id}/read`, { method: 'PUT' }),
  /** Marks the task unread until it is opened again. */
  markUnread: (id: string) => request<void>(`/tasks/${id}/read`, { method: 'DELETE' }),
}
