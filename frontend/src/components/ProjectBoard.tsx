import { useState } from 'react'
import type { MilestoneProgress } from '../api/projects'
import type { TaskItem } from '../api/tasks'
import { avatar } from '../lib/avatar'
import { formatDueDate } from '../lib/dates'
import { isOverdue } from '../lib/taskViews'
import { takeoverMark } from '../lib/takeover'
import Icon from './Icon'

export type ProjectBoardGrouping = 'state' | 'milestone'

interface Props {
  /** The project's tasks shown: open ones and those completed recently. */
  tasks: TaskItem[]
  /** The project's milestones, for the board by milestone. */
  milestones: MilestoneProgress[]
  today: string
  grouping: ProjectBoardGrouping
  onOpen: (task: TaskItem) => void
  /**
   * Moves a task the user created to another milestone (null: none). Resolves to an error message, or null on
   * success.
   */
  onMoveToMilestone: (task: TaskItem, milestoneId: string | null) => Promise<string | null>
}

interface Column {
  key: string
  title: string
  detail?: string
  tone?: 'danger' | 'done'
  tasks: TaskItem[]
  /** The milestone a card dropped here goes to; undefined where nothing can be dropped. */
  milestoneId?: string | null
}

const PRIORITY: Record<TaskItem['priority'], { label: string; icon: 'priorityHigh' | 'priorityMedium' | 'priorityLow' }> = {
  high: { label: 'Prioritate ridicată', icon: 'priorityHigh' },
  medium: { label: 'Prioritate medie', icon: 'priorityMedium' },
  low: { label: 'Prioritate scăzută', icon: 'priorityLow' },
}

/** Open ones first, by due date; then completed ones, the latest first. */
function byWork(a: TaskItem, b: TaskItem): number {
  if (a.isCompleted !== b.isCompleted) return a.isCompleted ? 1 : -1
  if (a.isCompleted) return (b.completedAt ?? '').localeCompare(a.completedAt ?? '')
  return (a.dueDate ?? '9999').localeCompare(b.dueDate ?? '9999') || a.title.localeCompare(b.title, 'ro')
}

function columnsFor(tasks: TaskItem[], milestones: MilestoneProgress[], grouping: ProjectBoardGrouping): Column[] {
  if (grouping === 'state') {
    const waitingOnGroup = (t: TaskItem) => !t.isCompleted && !t.assignee && t.group !== null
    return [
      { key: 'group', title: 'De preluat', tasks: tasks.filter(waitingOnGroup) },
      { key: 'open', title: 'De făcut', tasks: tasks.filter((t) => t.state === 'open' && !waitingOnGroup(t)) },
      { key: 'waiting', title: 'În așteptare', tasks: tasks.filter((t) => t.state === 'waiting' && !waitingOnGroup(t)) },
      { key: 'done', title: 'Finalizate', tone: 'done', tasks: tasks.filter((t) => t.isCompleted) },
    ].map((c) => ({ ...c, tasks: [...c.tasks].sort(byWork) }) as Column)
  }
  const known = new Set(milestones.map((m) => m.id))
  const columns: Column[] = milestones.map((m) => ({
    key: m.id,
    title: m.name,
    detail: m.dueDate ? formatDueDate(m.dueDate) : undefined,
    tone: m.state === 'late' ? 'danger' : m.state === 'done' ? 'done' : undefined,
    tasks: tasks.filter((t) => t.milestone?.id === m.id).sort(byWork),
    milestoneId: m.id,
  }))
  columns.push({
    key: 'none',
    title: 'Fără etapă',
    tasks: tasks.filter((t) => !t.milestone || !known.has(t.milestone.id)).sort(byWork),
    milestoneId: null,
  })
  return columns
}

/**
 * A project's tasks as a Kanban board (idea d): by state (De preluat, De făcut, În așteptare, Finalizate), or by
 * milestone. On the board by milestone, the tasks the user created move between milestones by dragging; everything
 * else about a task changes from its card, opened.
 */
export default function ProjectBoard({ tasks, milestones, today, grouping, onOpen, onMoveToMilestone }: Props) {
  const [dragged, setDragged] = useState<TaskItem | null>(null)
  const [over, setOver] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const columns = columnsFor(tasks, milestones, grouping)
  const canDrag = (task: TaskItem) => grouping === 'milestone' && task.access === 'creator' && !task.distributedFrom

  async function drop(column: Column) {
    const task = dragged
    setDragged(null)
    setOver(null)
    if (!task || column.milestoneId === undefined || (task.milestone?.id ?? null) === column.milestoneId) return
    setError(await onMoveToMilestone(task, column.milestoneId))
  }

  return (
    <div className="board project-board">
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="board-columns" style={{ gridTemplateColumns: `repeat(${columns.length}, minmax(220px, 1fr))` }}>
        {columns.map((column) => {
          const droppable = dragged !== null && column.milestoneId !== undefined && (dragged.milestone?.id ?? null) !== column.milestoneId
          return (
            <section
              key={column.key}
              className={['board-column', column.tone, droppable && 'can-drop', droppable && over === column.key && 'is-over']
                .filter(Boolean)
                .join(' ')}
              aria-label={column.title}
              onDragOver={(e) => {
                if (!droppable) return
                e.preventDefault()
                setOver(column.key)
              }}
              onDragLeave={() => setOver((current) => (current === column.key ? null : current))}
              onDrop={(e) => {
                e.preventDefault()
                void drop(column)
              }}
            >
              <header className="board-column-head">
                <h3>
                  {column.title}
                  {column.detail && <small>{column.detail}</small>}
                </h3>
                <span className="board-count">{column.tasks.length}</span>
              </header>
              <div className="board-column-body">
                <ul className="board-zone free">
                  {column.tasks.map((task) => (
                    <Card
                      key={task.id}
                      task={task}
                      today={today}
                      showMilestone={grouping === 'state'}
                      draggable={canDrag(task)}
                      dragging={dragged?.id === task.id}
                      onDragStart={() => setDragged(task)}
                      onDragEnd={() => {
                        setDragged(null)
                        setOver(null)
                      }}
                      onOpen={() => onOpen(task)}
                    />
                  ))}
                </ul>
              </div>
            </section>
          )
        })}
      </div>
    </div>
  )
}

interface CardProps {
  task: TaskItem
  today: string
  showMilestone: boolean
  draggable: boolean
  dragging: boolean
  onDragStart: () => void
  onDragEnd: () => void
  onOpen: () => void
}

/** A task as a card: its title, its labels (milestone, due date, late, on hold) and who has it. */
function Card({ task, today, showMilestone, draggable, dragging, onDragStart, onDragEnd, onOpen }: CardProps) {
  const holder = task.assignee ?? (task.group ? null : task.createdBy)
  const badge = holder ? avatar({ id: holder.id, name: holder.displayName }) : null
  const overdue = !task.isCompleted && isOverdue(task, today)
  const takeover = takeoverMark(task)
  const priority = PRIORITY[task.priority]
  return (
    <li
      className={['board-card', dragging && 'is-dragging', !draggable && 'fixed', task.isCompleted && 'done'].filter(Boolean).join(' ')}
      draggable={draggable}
      onDragStart={(e) => {
        e.dataTransfer.effectAllowed = 'move'
        e.dataTransfer.setData('text/plain', task.id)
        onDragStart()
      }}
      onDragEnd={onDragEnd}
    >
      <button type="button" className="board-card-open" onClick={onOpen}>
        <span className="board-card-title">{task.title}</span>
      </button>
      <div className="board-card-foot">
        <span className="board-card-labels">
          {showMilestone && task.milestone && <span className="board-lozenge">{task.milestone.name}</span>}
          {task.isCompleted ? (
            <span className="board-lozenge">Finalizat</span>
          ) : overdue && task.dueDate ? (
            <span className="board-lozenge danger">{formatDueDate(task.dueDate)}</span>
          ) : (
            task.dueDate && <span className="board-lozenge">{formatDueDate(task.dueDate)}</span>
          )}
          {task.state === 'waiting' && (
            <span className="board-lozenge warn" title={`În așteptare: ${task.waitingReason ?? ''}`}>
              În așteptare
            </span>
          )}
          {!holder && task.group && <span className="board-lozenge">{task.group.name}</span>}
          {takeover && (
            <span className="board-lozenge" title={takeover.title}>
              {takeover.label}
            </span>
          )}
        </span>
        {task.priority !== 'medium' && (
          <span className={`board-priority ${task.priority}`} title={priority.label}>
            <Icon name={priority.icon} size={14} />
            <span className="visually-hidden">{priority.label}</span>
          </span>
        )}
        {holder && badge && (
          <span className="board-avatar" style={{ background: badge.colour }} title={holder.displayName}>
            {badge.letters}
          </span>
        )}
      </div>
    </li>
  )
}
