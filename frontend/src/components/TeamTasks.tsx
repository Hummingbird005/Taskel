import { useEffect, useMemo, useState } from 'react'
import type { User } from '../api/auth'
import { attachmentsApi } from '../api/attachments'
import { ApiError } from '../api/client'
import type { TaskItem } from '../api/tasks'
import { teamApi, type Reschedule, type Team as TeamData } from '../api/team'
import type { UserSummary } from '../api/users'
import { addDaysIso, formatLongDate } from '../lib/dates'
import { compareWithinDay, isOverdue } from '../lib/taskViews'
import { rescheduleError } from '../lib/reschedule'
import { reassignError } from '../lib/reassign'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { TaskListSkeleton } from './ui/Skeleton'
import Icon from './Icon'
import MemberReassignDialog from './MemberReassignDialog'
import TaskDetail from './TaskDetail'
import TeamBoard from './TeamBoard'
import TaskRow from './TaskRow'

interface Props {
  user: User
  today: string
  onSessionExpired: () => void
}

interface DayGroup {
  key: string
  label: string
  tone?: 'danger'
  tasks: TaskItem[]
}

/** Who answers for a task in the team's list: the person it is assigned to, or its creator. */
const responsibleOf = (task: TaskItem) => task.assignee ?? task.createdBy

/**
 * The open tasks by day: overdue first, then each day with tasks on it, then those without a due date, then the
 * recently completed. Within a day, in the order the day's work is done.
 */
function groupByDay(tasks: TaskItem[], today: string): DayGroup[] {
  const open = tasks.filter((t) => !t.isCompleted)
  const tomorrow = addDaysIso(today, 1)
  const groups: DayGroup[] = []
  const overdue = open.filter((t) => isOverdue(t, today)).sort((a, b) => (a.dueDate ?? '').localeCompare(b.dueDate ?? '') || compareWithinDay(a, b))
  if (overdue.length) groups.push({ key: 'overdue', label: 'Întârziate', tone: 'danger', tasks: overdue })

  const days = [...new Set(open.filter((t) => t.dueDate && t.dueDate >= today).map((t) => t.dueDate as string))].sort()
  for (const day of days) {
    const label = day === today ? 'Azi' : day === tomorrow ? 'Mâine' : formatLongDate(day)
    groups.push({ key: day, label, tasks: open.filter((t) => t.dueDate === day).sort(compareWithinDay) })
  }
  const undated = open.filter((t) => !t.dueDate).sort(compareWithinDay)
  if (undated.length) groups.push({ key: 'none', label: 'Fără termen', tasks: undated })
  const done = tasks
    .filter((t) => t.isCompleted)
    .sort((a, b) => (b.completedAt ?? '').localeCompare(a.completedAt ?? ''))
  if (done.length) groups.push({ key: 'done', label: 'Finalizate în ultimele 2 săptămâni', tasks: done })
  return groups
}

/**
 * For managers: every task the people of their department answer for, by day, with a filter by person. A task
 * opens for reading; it can be moved to another day or given to someone else.
 */
export default function TeamTasks({ user, today, onSessionExpired }: Props) {
  const [department, setDepartment] = useState<string | null>(null)
  const [team, setTeam] = useState<TeamData | null>(null)
  const [tasks, setTasks] = useState<TaskItem[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [person, setPerson] = useState('')
  const [project, setProject] = useState('')
  const [openId, setOpenId] = useState<string | null>(null)
  const [version, setVersion] = useState(0)
  const [reassigning, setReassigning] = useState(false)
  const [mode, setMode] = useState<'list' | 'board'>('list')

  useEffect(() => {
    let cancelled = false
    Promise.all([teamApi.get(today, department), teamApi.tasks(department)])
      .then(([teamData, list]) => {
        if (cancelled) return
        setTeam(teamData)
        setTasks(list)
        setError(null)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca task-urile echipei.')
      })
    return () => {
      cancelled = true
    }
  }, [today, department, version, onSessionExpired])

  const shown = useMemo(
    () => (tasks ?? []).filter((t) => (!person || responsibleOf(t).id === person) && (!project || t.project?.id === project)),
    [tasks, person, project],
  )
  // The projects of the department's tasks, for the filter.
  const projects = useMemo(() => {
    const byId = new Map<string, string>()
    for (const t of tasks ?? []) if (t.project) byId.set(t.project.id, t.project.name)
    return [...byId].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name, 'ro'))
  }, [tasks])
  const groups = useMemo(() => groupByDay(shown, today), [shown, today])
  const openTask = tasks?.find((t) => t.id === openId) ?? null

  async function reschedule(task: TaskItem, change: Reschedule): Promise<string | null> {
    try {
      const updated = await teamApi.reschedule(task.id, change)
      setTasks((prev) => prev?.map((t) => (t.id === updated.id ? updated : t)) ?? null)
      // On the new day, a level may have pushed other tasks down.
      if (updated.priorityLevel != null) setTasks(await teamApi.tasks(department))
      return null
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        onSessionExpired()
        return null
      }
      return rescheduleError(err)
    }
  }

  async function giveTo(given: TaskItem[], to: UserSummary, note: string): Promise<string | null> {
    try {
      const moved = await teamApi.reassignHeld(given.map((t) => t.id), to.id, note)
      // Also the levels of the new holder's other tasks, and tasks that left the department with a substitute.
      const byId = new Map(moved.map((t) => [t.id, t]))
      setTasks((prev) => prev?.map((t) => byId.get(t.id) ?? t) ?? null)
      setVersion((v) => v + 1)
      return null
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        onSessionExpired()
        return null
      }
      return reassignError(err, given, to.displayName)
    }
  }

  if (error) {
    return (
      <p className="error" role="alert">
        {error}
      </p>
    )
  }
  if (!team || !tasks) return <TaskListSkeleton rows={6} />

  const personShown = team.members.find((m) => m.user.id === person)?.user ?? null
  const canChooseDepartment = user.role === 'admin' && team.departments.length > 0
  return (
    <div className="team-tasks">
      <div className="team-tasks-toolbar">
        {canChooseDepartment && (
          <label className="team-department">
            <span>Departament</span>
            <select
              value={team.department ?? ''}
              onChange={(e) => {
                setPerson('')
                setProject('')
                setDepartment(e.target.value || null)
              }}
              aria-label="Departament"
            >
              {!team.department && <option value="">Alege un departament</option>}
              {team.departments.map((name) => (
                <option key={name} value={name}>
                  {name}
                </option>
              ))}
            </select>
          </label>
        )}
        {team.members.length > 0 && (
          <label className="team-department">
            <span>Persoana</span>
            <select value={person} onChange={(e) => setPerson(e.target.value)} aria-label="Persoana">
              <option value="">Toată echipa</option>
              {team.members.map((m) => (
                <option key={m.user.id} value={m.user.id}>
                  {m.user.displayName} ({m.stats.open})
                </option>
              ))}
            </select>
          </label>
        )}
        {projects.length > 0 && (
          <label className="team-department">
            <span>Proiect</span>
            <select value={project} onChange={(e) => setProject(e.target.value)} aria-label="Proiect">
              <option value="">Toate task-urile</option>
              {projects.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
        )}
        {personShown && (
          <Button small onClick={() => setReassigning(true)}>
            <Icon name="forward" />
            Realocă task-uri
          </Button>
        )}
        <p className="muted team-tasks-hint">
          {mode === 'board'
            ? 'Trage cardurile: în sus sau în jos schimbi nivelul, pe altă zi schimbi termenul. Fiecare mutare cere un motiv, trimis persoanei pe email.'
            : 'Deschide un task ca să-l citești, să-l muți sau să-l dai altcuiva. Fiecare mutare cere un motiv, pe care persoana responsabilă îl primește pe email.'}
        </p>
      </div>

      <div className="tabs team-tasks-tabs" role="tablist" aria-label="Cum sunt arătate task-urile">
        <button type="button" role="tab" aria-selected={mode === 'list'} onClick={() => setMode('list')}>
          <Icon name="menu" />
          Listă
        </button>
        <button type="button" role="tab" aria-selected={mode === 'board'} onClick={() => setMode('board')}>
          <Icon name="board" />
          Kanban
        </button>
      </div>

      {!team.department ? (
        <EmptyState icon="users" title="Niciun departament">
          {user.role === 'admin' ? 'Alege un departament.' : 'Contul tău nu are un departament setat.'}
        </EmptyState>
      ) : mode === 'board' ? (
        person ? (
          <TeamBoard
            tasks={shown.filter((t) => !t.isCompleted)}
            today={today}
            onOpen={(task) => setOpenId(task.id)}
            onReschedule={reschedule}
          />
        ) : (
          <EmptyState icon="user" title="Alege o persoană">
            Tabla kanban arată task-urile unei singure persoane, pe zile. Alege-o mai sus, la „Persoana”.
          </EmptyState>
        )
      ) : groups.length === 0 ? (
        <EmptyState icon="inbox" title="Niciun task">
          {person ? 'Persoana aleasă nu are task-uri.' : 'Nimeni din echipă nu are task-uri.'}
        </EmptyState>
      ) : (
        groups.map((group) => (
          <section key={group.key} className="task-group">
            <h2 className={['divider', group.tone].filter(Boolean).join(' ')}>
              <span>
                {group.label} <span className="divider-count">{group.tasks.length}</span>
              </span>
            </h2>
            <ul className="task-list">
              {group.tasks.map((task) => (
                <TaskRow key={task.id} task={task} today={today} onOpen={() => setOpenId(task.id)} showHolder />
              ))}
            </ul>
          </section>
        ))
      )}

      {reassigning && personShown && (
        <MemberReassignDialog
          member={personShown}
          department={team.department}
          people={team.members.map((m) => m.user)}
          onSessionExpired={onSessionExpired}
          onChanged={() => setVersion((v) => v + 1)}
          onClose={() => setReassigning(false)}
        />
      )}

      {openTask && (
        <TaskDetail
          task={openTask}
          today={today}
          attachmentUrl={(file) => attachmentsApi.memberDownloadUrl(responsibleOf(openTask).id, openTask.id, file.id)}
          onReschedule={(change) => reschedule(openTask, change)}
          reassign={{ people: team.members.map((m) => m.user), onSubmit: giveTo }}
          onClose={() => setOpenId(null)}
        />
      )}
    </div>
  )
}
