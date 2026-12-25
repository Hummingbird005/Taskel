import { useEffect, useRef, useState } from 'react'
import { ApiError } from '../api/client'
import type { TaskItem } from '../api/tasks'
import { teamApi } from '../api/team'
import type { UserSummary } from '../api/users'
import { formatDueDate } from '../lib/dates'
import { reassignError, waitsForAnswers } from '../lib/reassign'
import { compareWithinDay } from '../lib/taskViews'
import { tasksLabel } from '../lib/text'
import Icon from './Icon'
import ReassignHeldForm from './ReassignHeldForm'

interface Props {
  member: UserSummary
  department: string | null
  /** The department's people, to give the tasks to. */
  people: UserSummary[]
  onSessionExpired: () => void
  /** Some tasks went to someone else. */
  onChanged: () => void
  onClose: () => void
}

const byDay = (a: TaskItem, b: TaskItem) =>
  (a.dueDate ?? '9999').localeCompare(b.dueDate ?? '9999') || compareWithinDay(a, b)

function details(task: TaskItem): string {
  return [task.project?.name, task.dueDate && `termen ${formatDueDate(task.dueDate)}`, waitsForAnswers(task) && 'așteaptă răspunsurile colegilor']
    .filter(Boolean)
    .join(' · ')
}

/** One person's open tasks, for their manager to choose which ones a colleague takes over. */
export default function MemberReassignDialog({ member, department, people, onSessionExpired, onChanged, onClose }: Props) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [tasks, setTasks] = useState<TaskItem[] | null>(null)
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set())
  const [failed, setFailed] = useState(false)
  const [done, setDone] = useState<string | null>(null)

  useEffect(() => {
    const element = dialog.current
    if (element && !element.open) element.showModal()
  }, [])

  useEffect(() => {
    let cancelled = false
    teamApi
      .memberTasks(member.id, department)
      .then((loaded) => {
        if (!cancelled) setTasks(loaded.filter((t) => !t.isCompleted).sort(byDay))
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setFailed(true)
      })
    return () => {
      cancelled = true
    }
  }, [member.id, department, onSessionExpired])

  const free = tasks?.filter((t) => !waitsForAnswers(t)) ?? []
  const all = free.length > 0 && free.every((t) => chosen.has(t.id))

  return (
    <dialog ref={dialog} className="task-dialog absence-dialog" aria-labelledby="member-reassign-title" onClose={onClose}>
      <header className="task-dialog-head">
        <h2 id="member-reassign-title">Realocă task-uri: {member.displayName}</h2>
        <button type="button" className="dialog-close" onClick={() => dialog.current?.close()} aria-label="Închide">
          <Icon name="close" />
        </button>
      </header>
      <div className="absence-dialog-body">
        <p className="muted">
          Task-urile alese trec imediat la persoana aleasă. Cine le-a creat rămâne creatorul lor. Amândoi primesc câte un email.
        </p>
        {failed && (
          <p className="error" role="alert">
            Nu am putut încărca task-urile.
          </p>
        )}
        {!tasks && !failed && <p className="muted">Se încarcă…</p>}
        {done && <output className="saved">{done}</output>}
        {tasks?.length === 0 && <p className="muted">{member.displayName} nu are task-uri deschise.</p>}
        {tasks && tasks.length > 0 && (
          <>
            <div>
              {free.length > 1 && (
                <label className="handover-all">
                  <input type="checkbox" checked={all} onChange={() => setChosen(new Set(all ? [] : free.map((t) => t.id)))} />
                  <span>Toate</span>
                </label>
              )}
              <ul className="handover-list">
                {tasks.map((task) => (
                  <li key={task.id}>
                    <label className={waitsForAnswers(task) ? 'blocked' : undefined}>
                      <input
                        type="checkbox"
                        disabled={waitsForAnswers(task)}
                        checked={chosen.has(task.id)}
                        onChange={(e) => {
                          const next = new Set(chosen)
                          if (e.target.checked) next.add(task.id)
                          else next.delete(task.id)
                          setChosen(next)
                          setDone(null)
                        }}
                      />
                      <span>
                        <b>{task.title}</b>
                        <small className="muted">{details(task)}</small>
                      </span>
                    </label>
                  </li>
                ))}
              </ul>
            </div>
            <ReassignHeldForm
              tasks={tasks.filter((t) => chosen.has(t.id))}
              people={people.filter((p) => p.id !== member.id)}
              onSubmit={async (given, to, note) => {
                try {
                  const moved = await teamApi.reassignHeld(given.map((t) => t.id), to.id, note)
                  const ids = new Set(moved.map((t) => t.id))
                  // To the substitute, when the chosen person is on leave.
                  const names = [...new Set(moved.map((t) => (t.assignee ?? t.createdBy).displayName))].join(', ')
                  setTasks(tasks.filter((t) => !ids.has(t.id)))
                  setChosen(new Set())
                  setDone(`${moved.length === 1 ? 'Un task a ajuns' : `${tasksLabel(moved.length)} au ajuns`} la ${names}.`)
                  onChanged()
                  return null
                } catch (err) {
                  if (err instanceof ApiError && err.status === 401) {
                    onSessionExpired()
                    return null
                  }
                  return reassignError(err, given, to.displayName)
                }
              }}
            />
          </>
        )}
      </div>
    </dialog>
  )
}
