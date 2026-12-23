import { Fragment, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import type { TaskItem } from '../api/tasks'
import { avatar } from '../lib/avatar'
import { formatDueDate } from '../lib/dates'
import {
  byActivity,
  byDueDate,
  emailOrigin,
  inboxTime,
  isUnread,
  lastActivityAt,
  matchesFilter,
  needsReply,
  senderOf,
  snippetOf,
  type InboxFilter,
} from '../lib/inbox'
import { isOverdue } from '../lib/taskViews'
import { takeoverMark } from '../lib/takeover'
import Icon from './Icon'

interface Props {
  /** The tasks of the selected view, as found by the search; the inbox sorts them by their last activity. */
  tasks: TaskItem[]
  today: string
  currentUserId: string
  /** The reader's name, for the avatar of their own tasks. */
  currentUserName: string
  /** The task open in the reading pane, or in its dialog on a narrow screen. */
  selectedId: string | null
  onSelect: (id: string) => void
  onToggleUnread: (task: TaskItem) => void
  /**
   * The reading pane, for the selected task, with the inbox's own buttons to show in its header. Left out on a narrow
   * screen, where the list fills the page and a task opens over it.
   */
  renderDetail?: (task: TaskItem, tools: ReactNode) => ReactNode
  /** What to show when nothing matches, filters aside. */
  empty: ReactNode
  /** Shown at the end of the list, such as the button that loads older tasks. */
  footer?: ReactNode
}

const FILTERS: { id: InboxFilter; label: string; title?: string }[] = [
  { id: 'all', label: 'Toate' },
  { id: 'overdue', label: 'Întârziate' },
  { id: 'unread', label: 'Necitite' },
  { id: 'reply', label: 'De răspuns', title: 'Emailuri încă deschise la care trebuie să răspunzi' },
]

const NONE: Record<InboxFilter, string> = {
  all: '',
  overdue: 'Nimic întârziat aici.',
  unread: 'Ai citit tot ce e aici.',
  reply: 'Niciun email nu așteaptă un răspuns de la tine.',
}

/** A key pressed while typing is the typing's, not a shortcut. */
const isTyping = (target: EventTarget | null) =>
  target instanceof HTMLElement && (target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName))

/**
 * The task lists as a mail program's inbox: newest activity first, unread in bold with a dot, and the selected task
 * read beside the list. Arrow keys move through the list, U marks read or unread, R goes to the reply.
 */
export default function InboxView({ tasks, today, currentUserId, currentUserName, selectedId, onSelect, onToggleUnread, renderDetail, empty, footer }: Props) {
  const [filter, setFilter] = useState<InboxFilter>('all')
  const list = useRef<HTMLUListElement>(null)

  // Overdue tasks lead, most overdue first; then the rest, newest activity first.
  const overdue = useMemo(() => tasks.filter((t) => isOverdue(t, today)).sort(byDueDate), [tasks, today])
  const recent = useMemo(() => tasks.filter((t) => !isOverdue(t, today)).sort(byActivity), [tasks, today])
  const sorted = useMemo(() => [...overdue, ...recent], [overdue, recent])
  const counts = useMemo(
    () => ({
      all: sorted.length,
      overdue: overdue.length,
      unread: sorted.filter(isUnread).length,
      reply: sorted.filter(needsReply).length,
    }),
    [sorted, overdue],
  )
  // The open task stays in the list after it stops matching the filter (it was just read), until another is opened.
  const shown = useMemo(
    () => sorted.filter((t) => matchesFilter(t, filter, today) || t.id === selectedId),
    [sorted, filter, today, selectedId],
  )
  // In Toate, a heading over the overdue tasks and one over the rest, when there are both.
  const split = filter === 'all' && overdue.length > 0 && recent.length > 0
  const firstRecent = split ? shown.findIndex((t) => !isOverdue(t, today)) : -1
  const selected = selectedId ? sorted.find((t) => t.id === selectedId) : undefined
  const index = selected ? shown.findIndex((t) => t.id === selected.id) : -1

  function move(step: number) {
    const next = shown[index < 0 ? (step > 0 ? 0 : shown.length - 1) : index + step]
    if (!next) return
    onSelect(next.id)
    list.current?.querySelector<HTMLElement>(`[data-task="${next.id}"]`)?.scrollIntoView({ block: 'nearest' })
  }

  // Shortcuts, as in a mail program, while no dialog is open and nothing is being typed.
  const keys = useRef<(event: KeyboardEvent) => void>(() => {})
  useEffect(() => {
    keys.current = (event) => {
      if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey || isTyping(event.target)) return
      if (document.querySelector('dialog[open]')) return
      const key = event.key.toLowerCase()
      if (key === 'arrowdown' || key === 'j') move(1)
      else if (key === 'arrowup' || key === 'k') move(-1)
      else if (key === 'u' && selected) onToggleUnread(selected)
      else if (key === 'r' && selected && renderDetail) {
        const reply = document.querySelector<HTMLTextAreaElement>('.inbox-pane .reply-box textarea')
        if (!reply) return
        reply.focus()
        reply.scrollIntoView({ block: 'nearest' })
      } else return
      event.preventDefault()
    }
  })
  useEffect(() => {
    const listener = (event: KeyboardEvent) => keys.current(event)
    window.addEventListener('keydown', listener)
    return () => window.removeEventListener('keydown', listener)
  }, [])

  const tools = selected && (
    <>
      <button
        type="button"
        className="icon-button"
        onClick={() => onToggleUnread(selected)}
        title={isUnread(selected) ? 'Marchează ca citit (U)' : 'Marchează ca necitit (U)'}
        aria-label={isUnread(selected) ? 'Marchează ca citit' : 'Marchează ca necitit'}
      >
        <Icon name={isUnread(selected) ? 'mail' : 'mailDot'} />
      </button>
      <span className="inbox-steps">
        <button type="button" className="icon-button" onClick={() => move(-1)} disabled={index <= 0} title="Task-ul anterior (↑)" aria-label="Task-ul anterior">
          <Icon name="chevronUp" />
        </button>
        <button
          type="button"
          className="icon-button"
          onClick={() => move(1)}
          disabled={index < 0 || index >= shown.length - 1}
          title="Task-ul următor (↓)"
          aria-label="Task-ul următor"
        >
          <Icon name="chevronDown" />
        </button>
      </span>
    </>
  )

  return (
    <div className={renderDetail ? 'inbox with-pane' : 'inbox'}>
      <div className="inbox-list-pane">
        <div className="segmented inbox-filters" role="group" aria-label="Filtrează task-urile">
          {FILTERS.map((f) => (
            <button key={f.id} type="button" aria-pressed={filter === f.id} onClick={() => setFilter(f.id)} title={f.title}>
              {f.label}
              {f.id !== 'all' && counts[f.id] > 0 && (
                <span className={f.id === 'overdue' ? 'segmented-count danger' : 'segmented-count'}>{counts[f.id]}</span>
              )}
            </button>
          ))}
        </div>
        {shown.length === 0 ? (
          <>
            {sorted.length === 0 ? empty : <p className="inbox-none muted">{NONE[filter]}</p>}
            {footer}
          </>
        ) : (
          <ul ref={list} className="inbox-list" aria-label="Task-uri">
            {shown.map((task, i) => (
              <Fragment key={task.id}>
                {split && i === 0 && (
                  <li className="inbox-section danger" role="presentation">
                    Întârziate <span>{overdue.length}</span>
                  </li>
                )}
                {split && i === firstRecent && (
                  <li className="inbox-section" role="presentation">
                    Recente
                  </li>
                )}
                <InboxRow
                  task={task}
                  today={today}
                  currentUserId={currentUserId}
                  currentUserName={currentUserName}
                  selected={task.id === selectedId}
                  onOpen={() => onSelect(task.id)}
                />
              </Fragment>
            ))}
            {footer && (
              <li className="inbox-footer" role="presentation">
                {footer}
              </li>
            )}
          </ul>
        )}
        <p className="inbox-keys muted" aria-hidden="true">
          <kbd>↑</kbd>
          <kbd>↓</kbd> navighează · <kbd>U</kbd> citit / necitit{renderDetail && <> · <kbd>R</kbd> răspunde</>}
        </p>
      </div>
      {renderDetail && (
        <div className="inbox-pane">
          {selected ? (
            renderDetail(selected, tools)
          ) : (
            <div className="inbox-pane-empty">
              <Icon name="inbox" size={36} />
              <p>Alege un task din listă ca să-l citești aici.</p>
            </div>
          )}
        </div>
      )}
    </div>
  )
}

/** How many of the people a task was given out to answered. */
function answeredText(task: TaskItem): string | null {
  const copies = task.distributions ?? []
  if (copies.length === 0) return null
  return `${copies.filter((c) => c.state === 'completed').length} din ${copies.length} au răspuns`
}

/** One task in the inbox: who it is from, when, the subject, the start of the last message, and a few chips. */
function InboxRow({
  task,
  today,
  currentUserId,
  currentUserName,
  selected,
  onOpen,
}: {
  task: TaskItem
  today: string
  currentUserId: string
  currentUserName: string
  selected: boolean
  onOpen: () => void
}) {
  const unread = isUnread(task)
  const email = emailOrigin(task)
  const sender = senderOf(task, currentUserId, currentUserName)
  const { letters, colour } = avatar({ ...sender, name: sender.avatarName ?? sender.name })
  const snippet = snippetOf(task, currentUserId)
  const overdue = isOverdue(task, today)
  const answered = answeredText(task)
  const takeover = takeoverMark(task)
  const at = lastActivityAt(task)
  const classes = ['inbox-row', unread && 'unread', selected && 'selected', email && 'from-email', `state-${task.state}`]

  return (
    <li className={classes.filter(Boolean).join(' ')} data-task={task.id}>
      <button type="button" className="inbox-row-open" onClick={onOpen} aria-current={selected || undefined}>
        {email ? (
          <span className="inbox-avatar email" title={`Venit pe email de la ${email.email ?? email.name}`}>
            <Icon name="mail" size={17} />
          </span>
        ) : (
          <span className="inbox-avatar" style={{ background: colour }} aria-hidden="true">
            {letters}
          </span>
        )}
        <span className="inbox-row-main">
          <span className="inbox-row-top">
            <span className="inbox-who">
              {unread && <span className="visually-hidden">Necitit. </span>}
              {email && <span className="visually-hidden">Din email, de la </span>}
              {sender.name}
            </span>
            <time dateTime={at}>{inboxTime(at)}</time>
          </span>
          <span className="inbox-title">
            {task.priorityLevel != null && !task.isCompleted && <span className="level-badge">{task.priorityLevel}</span>}
            {task.title}
          </span>
          <span className="inbox-snippet">
            {snippet.who && <b>{snippet.who}: </b>}
            {snippet.text}
          </span>
          <span className="inbox-chips">
            {email && (
              <span className="chip source-email">
                <Icon name="mail" size={12} />
                Email
              </span>
            )}
            {needsReply(task) && (
              <span className="chip reply">
                <Icon name="reply" size={12} />
                Răspuns de dat
              </span>
            )}
            {task.state === 'waiting' && (
              <span className="chip waiting">
                <Icon name="clock" size={12} />
                În așteptare
              </span>
            )}
            {task.state === 'completed' && (
              <span className="chip done">
                <Icon name="check" size={12} />
                Finalizat
              </span>
            )}
            {task.dueDate && !task.isCompleted && (
              <span className={`chip due${overdue ? ' overdue' : ''}`}>
                <Icon name="calendar" size={12} />
                {task.dueDate === today ? 'azi' : formatDueDate(task.dueDate)}
              </span>
            )}
            {takeover && (
              <span className="chip takeover" title={takeover.title}>
                <Icon name="forward" size={12} />
                {takeover.label}
              </span>
            )}
            {answered && (
              <span className="chip">
                <Icon name="users" size={12} />
                {answered}
              </span>
            )}
            {task.attachments.length > 0 && (
              <span className="chip">
                <Icon name="paperclip" size={12} />
                {task.attachments.length}
              </span>
            )}
          </span>
        </span>
        {unread && <span className="inbox-dot" aria-hidden="true" />}
      </button>
    </li>
  )
}
