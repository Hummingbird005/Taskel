import { useEffect, useState } from 'react'
import { attachmentsApi } from '../api/attachments'
import { ApiError } from '../api/client'
import { teamApi, type ReassignEntry, type TeamMember } from '../api/team'
import type { TaskItem } from '../api/tasks'
import { formatTimestamp } from '../lib/dates'
import { tasksLabel } from '../lib/text'
import { AwayNotice } from './Away'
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

type Lists =
  | { status: 'loading' }
  | { status: 'error' }
  | { status: 'ready'; held: ReassignEntry[]; created: ReassignEntry[] }

/** Which list: tasks the person held, to give to someone; or tasks they created, to give a new creator. */
type Kind = 'held' | 'created'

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

/** How many of the tasks that hold back a reassignment are named; the rest are counted. */
const NAMED_TASKS = 3

/** Why nothing was given: the tasks in projects the chosen person is not in, and what to do about them. */
function outsideProjectMessage(tasks: TaskItem[], chosen: number, person: string): string {
  const nothing = chosen > 1 ? ' Niciun task nu a fost dat.' : ''
  if (tasks.length === 1) {
    const [{ title, project }] = tasks
    const fix = chosen > 1 ? 'Adaugă persoana în proiect sau debifează task-ul.' : 'Adaugă persoana în proiect sau alege pe altcineva.'
    return `„${title}” e în proiectul „${project?.name}”, din care ${person} nu face parte.${nothing} ${fix}`
  }
  const named = tasks.slice(0, NAMED_TASKS).map((t) => `„${t.title}” (${t.project?.name})`).join(', ')
  const more = tasks.length > NAMED_TASKS ? ` și încă ${tasks.length - NAMED_TASKS}` : ''
  const fix = chosen > tasks.length ? 'Adaugă persoana în proiect sau debifează aceste task-uri.' : 'Adaugă persoana în proiect sau alege pe altcineva.'
  return `${tasksLabel(tasks.length)} sunt în proiecte din care ${person} nu face parte: ${named}${more}.${nothing} ${fix}`
}

/**
 * The open tasks people left when they moved to another department or left the organization: those they held, which
 * nobody works on until the manager gives them to someone (or back to their group); and those they created and others
 * hold, which need a new creator to get the answer.
 */
/** Still in this department: what they left behind is from a project they were taken out of. */
function sameDepartment(nowIn: string | null, department: string | null): boolean {
  return (nowIn?.trim().toLocaleLowerCase('ro') ?? '') === (department?.trim().toLocaleLowerCase('ro') ?? '')
}

export default function TeamReassign({ department, members, anyone = false, today, onSessionExpired, onCountChanged }: Props) {
  const [state, setState] = useState<Lists>({ status: 'loading' })
  const [opened, setOpened] = useState<TaskItem | null>(null)

  useEffect(() => {
    let cancelled = false
    Promise.all([teamApi.toReassign(department), teamApi.creatorsToChoose(department)])
      .then(([held, created]) => !cancelled && setState({ status: 'ready', held, created }))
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

  const { held, created } = state
  const handled = (kind: Kind, ids: Set<string>) => {
    const next = {
      held: kind === 'held' ? held.filter((e) => !ids.has(e.task.id)) : held,
      // A task the leaver held and created, once given, is the new person's entirely.
      created: created.filter((e) => !ids.has(e.task.id)),
    }
    setState({ status: 'ready', ...next })
    onCountChanged(next.held.length + next.created.length)
  }
  const shared = { members, department, anyone, today, onSessionExpired, onOpen: setOpened }

  return (
    <div className="team-reassign">
      {held.length === 0 && created.length === 0 ? (
        <EmptyState icon="checkCircle" title="Nimic de realocat">
          Când cineva se mută în alt departament, pleacă din organizație sau iese dintr-un proiect, task-urile lui deschise ajung aici, ca să le dai altcuiva din echipă.
        </EmptyState>
      ) : (
        <p className="muted">
          {department === null
            ? 'Task-urile deschise ale oamenilor fără departament care s-au mutat sau au plecat.'
            : 'Task-urile deschise ale colegilor care s-au mutat în alt departament, au plecat din organizație sau au ieșit dintr-un proiect. Ce au rezolvat aici rămâne în „Arhivă”.'}
        </p>
      )}

      {held.length > 0 && (
        <ReassignList
          kind="held"
          title="De dat cuiva"
          hint="Le lucrau ei. Nu le mai lucrează nimeni până nu le dai cuiva din echipă sau înapoi în grupul din care au fost preluate."
          entries={held}
          onHandled={(ids) => handled('held', ids)}
          {...shared}
        />
      )}
      {created.length > 0 && (
        <ReassignList
          kind="created"
          title="Au nevoie de un nou creator"
          hint="Le-au creat ei și le lucrează alții. Cine devine creatorul primește răspunsul când sunt finalizate."
          entries={created}
          onHandled={(ids) => handled('created', ids)}
          {...shared}
        />
      )}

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

interface ListProps {
  kind: Kind
  title: string
  hint: string
  entries: ReassignEntry[]
  members: TeamMember[]
  /** The department whose lists these are (null: the administrators'). */
  department: string | null
  anyone: boolean
  today: string
  onSessionExpired: () => void
  onOpen: (task: TaskItem) => void
  /** The tasks given, to leave the list. */
  onHandled: (ids: Set<string>) => void
}

/** One of the two lists, with its own selection and the bar that gives the chosen tasks. */
function ReassignList({ kind, title, hint, entries, members, department, anyone, today, onSessionExpired, onOpen, onHandled }: ListProps) {
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const [person, setPerson] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState<'person' | 'group' | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)

  const toggle = (ids: string[], on: boolean) =>
    setSelected((prev) => {
      const next = new Set(prev)
      for (const id of ids) {
        if (on) next.add(id)
        else next.delete(id)
      }
      return next
    })
  const chosen = entries.filter((e) => selected.has(e.task.id))
  // Back to the group, when each chosen task was taken from one.
  const canReturn = kind === 'held' && chosen.length > 0 && chosen.every((e) => e.task.group)
  const label = kind === 'held' ? 'Dă-le lui' : 'Creator nou'
  const prefix = kind === 'held' ? 'reassign' : 'creator'

  const personName = () =>
    members.find((m) => m.user.id === person)?.user.displayName ?? knownPerson(person)?.displayName ?? 'persoana aleasă'

  async function give(to: 'person' | 'group') {
    if (selected.size === 0 || (to === 'person' && !person)) return
    setBusy(to)
    setError(null)
    setDone(null)
    try {
      const ids = [...selected]
      const given =
        kind === 'created'
          ? await teamApi.chooseCreator(ids, person, note)
          : await teamApi.reassign(ids, to === 'group' ? 'group' : person, note)
      const name = personName()
      const count = given.length === 1 ? 'Un task' : tasksLabel(given.length)
      setSelected(new Set())
      setNote('')
      setDone(
        to === 'group'
          ? `${count} ${given.length === 1 ? 'a ajuns' : 'au ajuns'} înapoi în grupul lor.`
          : kind === 'created'
            ? `${name} e acum creatorul: ${given.length === 1 ? 'un task' : tasksLabel(given.length)}.`
            : `${given.length === 1 ? 'Un task a fost dat' : `${tasksLabel(given.length)} au fost date`} lui ${name}.`,
      )
      onHandled(new Set(given.map((t) => t.id)))
    } catch (err) {
      const refused = err instanceof ApiError ? (err.fieldErrors.OutsideProject ?? []) : []
      const outside = entries.filter((e) => refused.includes(e.task.id)).map((e) => e.task)
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (outside.length > 0) setError(outsideProjectMessage(outside, selected.size, personName()))
      else if (err instanceof ApiError && err.status === 409) setError('Unele task-uri nu mai sunt în listă. Reîncarcă pagina.')
      else setError('Task-urile nu au putut fi realocate. Încearcă din nou.')
    } finally {
      setBusy(null)
    }
  }

  return (
    <section className="reassign-list" aria-labelledby={`${prefix}-title`}>
      <header className="reassign-list-head">
        <h2 id={`${prefix}-title`}>
          {title} <span className="tab-count">{entries.length}</span>
        </h2>
        <p className="muted">{hint}</p>
      </header>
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
                    ? `A plecat din organizație · din ${formatTimestamp(left.since)}`
                    : sameDepartment(left.nowIn, department)
                      ? `A ieșit din proiect · din ${formatTimestamp(left.since)}`
                      : `${left.nowIn ? `Acum în ${left.nowIn}` : 'Fără departament'} · din ${formatTimestamp(left.since)}`}{' '}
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
                  onOpen={() => onOpen(task)}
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
          void give('person')
        }}
      >
        <span className="reassign-count">
          {selected.size === 0 ? 'Alege task-urile' : `${tasksLabel(selected.size)} ${selected.size === 1 ? 'ales' : 'alese'}`}
        </span>
        {anyone ? (
          <div className="field reassign-to">
            <span>{label}</span>
            <TargetPicker groups={[]} value={person} onChange={setPerson} label={label} placeholder="Caută o persoană" />
          </div>
        ) : (
          <label className="field reassign-to">
            <span>{label}</span>
            <select value={person} onChange={(e) => setPerson(e.target.value)} aria-label={label}>
              <option value="">Alege o persoană</option>
              {members.map((m) => (
                <option key={m.user.id} value={m.user.id}>
                  {m.user.displayName} · {tasksLabel(m.stats.open)}
                  {m.user.awayUntil ? ' · în concediu' : ''}
                </option>
              ))}
            </select>
          </label>
        )}
        <label className="field reassign-note">
          <span>Mesaj (opțional)</span>
          <input value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} placeholder="Ce trebuie să știe" />
        </label>
        {kind === 'held' && person && <AwayNotice userIds={[person]} />}
        <div className="reassign-actions">
          {canReturn && (
            <Button loading={busy === 'group'} disabled={busy !== null} onClick={() => void give('group')}>
              <Icon name="users" />
              Înapoi în grup
            </Button>
          )}
          <Button type="submit" variant="primary" loading={busy === 'person'} disabled={selected.size === 0 || !person || busy !== null}>
            <Icon name={kind === 'held' ? 'forward' : 'user'} />
            {kind === 'held' ? 'Realocă' : 'Fă-l creator'}
          </Button>
        </div>
      </form>
    </section>
  )
}
