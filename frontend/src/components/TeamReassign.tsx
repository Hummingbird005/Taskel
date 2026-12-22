import { useEffect, useState } from 'react'
import { attachmentsApi } from '../api/attachments'
import { ApiError } from '../api/client'
import { teamApi, type ReassignEntry, type TeamMember } from '../api/team'
import type { TaskItem } from '../api/tasks'
import { formatTimestamp } from '../lib/dates'
import { tasksLabel } from '../lib/text'
import Icon from './Icon'
import TaskDetail from './TaskDetail'
import TaskRow from './TaskRow'
import TargetPicker from './TargetPicker'
import { knownPerson } from '../lib/people'
import Banner from './ui/Banner'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { TaskListSkeleton } from './ui/Skeleton'

interface Props {
  /** The department; null for the tasks of people who had none, which administrators give to anyone. */
  department: string | null
  /** The department's people, to give the tasks to. */
  members: TeamMember[]
  /** Administrators may give the tasks to anyone, found by searching. */
  anyone?: boolean
  today: string
  onSessionExpired: () => void
  /** How many tasks still wait, after a reassignment. */
  onCountChanged: (count: number) => void
}

type Entries = { status: 'loading' } | { status: 'error' } | { status: 'ready'; entries: ReassignEntry[] }

/** The tasks of one person who moved, as the list groups them. */
interface Left {
  from: ReassignEntry['from']
  nowIn: string | null
  since: string
  entries: ReassignEntry[]
}

function byPerson(entries: ReassignEntry[]): Left[] {
  const groups = new Map<string, Left>()
  for (const entry of entries) {
    const group = groups.get(entry.from.id)
    if (group) group.entries.push(entry)
    else groups.set(entry.from.id, { from: entry.from, nowIn: entry.nowIn, since: entry.since, entries: [entry] })
  }
  return [...groups.values()]
}

/**
 * The open tasks people held when they moved to another department. Nobody works on them until the manager gives
 * them to someone in the department: one, several or all at once.
 */
export default function TeamReassign({ department, members, anyone = false, today, onSessionExpired, onCountChanged }: Props) {
  const [state, setState] = useState<Entries>({ status: 'loading' })
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const [assignee, setAssignee] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const [opened, setOpened] = useState<TaskItem | null>(null)

  useEffect(() => {
    let cancelled = false
    teamApi
      .toReassign(department)
      .then((entries) => !cancelled && setState({ status: 'ready', entries }))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setState({ status: 'error' })
      })
    return () => {
      cancelled = true
    }
  }, [department, onSessionExpired])

  if (state.status === 'loading') return <TaskListSkeleton rows={4} />
  if (state.status === 'error') {
    return (
      <EmptyState error title="Lista nu a putut fi încărcată">
        Nu am putut încărca task-urile de realocat. Reîncearcă puțin mai târziu.
      </EmptyState>
    )
  }

  const { entries } = state
  const toggle = (ids: string[], on: boolean) =>
    setSelected((prev) => {
      const next = new Set(prev)
      for (const id of ids) {
        if (on) next.add(id)
        else next.delete(id)
      }
      return next
    })

  async function reassign() {
    if (!assignee || selected.size === 0) return
    setBusy(true)
    setError(null)
    setDone(null)
    try {
      const given = await teamApi.reassign([...selected], assignee, note)
      const ids = new Set(given.map((t) => t.id))
      const left = entries.filter((e) => !ids.has(e.task.id))
      const name =
        members.find((m) => m.user.id === assignee)?.user.displayName ?? knownPerson(assignee)?.displayName ?? 'persoana aleasă'
      setState({ status: 'ready', entries: left })
      setSelected(new Set())
      setNote('')
      setDone(`${given.length === 1 ? 'Un task a fost dat' : `${tasksLabel(given.length)} au fost date`} lui ${name}.`)
      onCountChanged(left.length)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 409) setError('Unele task-uri au fost deja date altcuiva. Reîncarcă pagina.')
      else setError('Task-urile nu au putut fi realocate. Încearcă din nou.')
    } finally {
      setBusy(false)
    }
  }

  if (entries.length === 0) {
    return (
      <div className="team-reassign">
        {done && <Banner tone="info" onClose={() => setDone(null)}>{done}</Banner>}
        <EmptyState icon="checkCircle" title="Nimic de realocat">
          Când cineva se mută în alt departament sau pleacă din organizație, task-urile lui deschise ajung aici, ca să le dai altcuiva din echipă.
        </EmptyState>
      </div>
    )
  }

  return (
    <div className="team-reassign">
      <p className="muted">
        {department === null
          ? 'Task-urile deschise ale oamenilor fără departament care s-au mutat sau au plecat. Nu le mai lucrează nimeni până nu le dai cuiva.'
          : 'Task-urile deschise ale colegilor care s-au mutat în alt departament sau au plecat din organizație. Nu le mai lucrează nimeni până nu le dai cuiva din echipă. Ce au rezolvat aici rămâne în „Arhivă”.'}
      </p>
      {error && <Banner onClose={() => setError(null)}>{error}</Banner>}
      {done && <Banner tone="info" onClose={() => setDone(null)}>{done}</Banner>}

      {byPerson(entries).map((left) => {
        const ids = left.entries.map((e) => e.task.id)
        const all = ids.every((id) => selected.has(id))
        return (
          <section key={left.from.id} className="reassign-group" aria-label={`Task-urile lui ${left.from.displayName}`}>
            <header className="reassign-group-head">
              <div>
                <h3>{left.from.displayName}</h3>
                <p className="muted">
                  {left.from.hasLeft
                    ? `A plecat din organizație pe ${formatTimestamp(left.since)}`
                    : `${left.nowIn ? `Acum în ${left.nowIn}` : 'Fără departament'} · mutat pe ${formatTimestamp(left.since)}`}{' '}
                  ·{' '}
                  {tasksLabel(left.entries.length)}
                </p>
              </div>
              <Button small onClick={() => toggle(ids, !all)}>
                <Icon name={all ? 'minus' : 'check'} />
                {all ? 'Deselectează' : 'Selectează toate'}
              </Button>
            </header>
            <ul className="task-list">
              {left.entries.map(({ task }) => (
                <TaskRow
                  key={task.id}
                  task={task}
                  today={today}
                  onOpen={() => setOpened(task)}
                  leading={
                    <input
                      type="checkbox"
                      className="reassign-check"
                      checked={selected.has(task.id)}
                      onChange={(e) => toggle([task.id], e.target.checked)}
                      aria-label={`Alege: ${task.title}`}
                    />
                  }
                />
              ))}
            </ul>
          </section>
        )
      })}

      <form
        className="reassign-bar"
        onSubmit={(e) => {
          e.preventDefault()
          void reassign()
        }}
      >
        <span className="reassign-count">
          {selected.size === 0 ? 'Alege task-urile' : `${tasksLabel(selected.size)} ${selected.size === 1 ? 'ales' : 'alese'}`}
        </span>
        {anyone ? (
          <div className="field reassign-to">
            <span>Dă-le lui</span>
            <TargetPicker groups={[]} value={assignee} onChange={setAssignee} label="Cui le dai" placeholder="Caută o persoană" />
          </div>
        ) : (
          <label className="field reassign-to">
            <span>Dă-le lui</span>
            <select value={assignee} onChange={(e) => setAssignee(e.target.value)} required aria-label="Cui le dai">
              <option value="">Alege o persoană</option>
              {members.map((m) => (
                <option key={m.user.id} value={m.user.id}>
                  {m.user.displayName} · {tasksLabel(m.stats.open)}
                </option>
              ))}
            </select>
          </label>
        )}
        <label className="field reassign-note">
          <span>Mesaj (opțional)</span>
          <input value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} placeholder="Ce trebuie să știe" />
        </label>
        <Button type="submit" variant="primary" loading={busy} disabled={selected.size === 0 || !assignee}>
          <Icon name="forward" />
          Realocă
        </Button>
      </form>

      {opened && (
        <TaskDetail
          task={opened}
          today={today}
          attachmentUrl={(file) => attachmentsApi.memberDownloadUrl(opened.assignee?.id ?? opened.createdBy.id, opened.id, file.id)}
          onClose={() => setOpened(null)}
        />
      )}
    </div>
  )
}
