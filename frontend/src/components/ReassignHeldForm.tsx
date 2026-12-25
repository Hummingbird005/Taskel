import { useState, type FormEvent } from 'react'
import type { TaskItem } from '../api/tasks'
import type { UserSummary } from '../api/users'
import { tasksLabel } from '../lib/text'
import { AwayNotice } from './Away'
import Icon from './Icon'
import Button from './ui/Button'

/** Gives the tasks to someone. Resolves to an error message, or null on success. */
export type ReassignHeld = (tasks: TaskItem[], to: UserSummary, note: string) => Promise<string | null>

interface Props {
  /** The tasks to give, held by the people below. */
  tasks: TaskItem[]
  /** The department's people; those who hold any of the tasks are not offered. */
  people: UserSummary[]
  onSubmit: ReassignHeld
}

/** For a manager: who gets the tasks someone in the department holds, and a message for both people. */
export default function ReassignHeldForm({ tasks, people, onSubmit }: Props) {
  const [person, setPerson] = useState('')
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const holders = new Set(tasks.map((t) => (t.assignee ?? t.createdBy).id))
  const offered = people.filter((p) => !holders.has(p.id))
  const chosen = offered.find((p) => p.id === person)
  const projects = [...new Set(tasks.map((t) => t.project?.id ?? null))]

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (busy || !chosen || tasks.length === 0) return
    setBusy(true)
    setError(null)
    const failure = await onSubmit(tasks, chosen, note)
    setBusy(false)
    if (failure) setError(failure)
    else {
      setPerson('')
      setNote('')
    }
  }

  return (
    <form className="reschedule-form" onSubmit={handleSubmit}>
      <label className="field">
        <span>Cine preia</span>
        <select
          value={chosen ? person : ''}
          onChange={(e) => {
            setPerson(e.target.value)
            setError(null)
          }}
          aria-label="Realocă lui"
        >
          <option value="">{offered.length === 0 ? 'Nu mai e nimeni în departament' : 'Alege o persoană'}</option>
          {offered.map((p) => (
            <option key={p.id} value={p.id}>
              {p.displayName}
              {p.awayUntil ? ' · în concediu' : ''}
            </option>
          ))}
        </select>
      </label>
      {chosen && <AwayNotice userIds={[chosen.id]} projectId={projects.length === 1 ? projects[0] : null} />}
      <label className="field">
        <span>Mesaj (opțional)</span>
        <textarea
          value={note}
          onChange={(e) => setNote(e.target.value)}
          placeholder="Îl primesc amândoi pe email și rămâne în istoric."
          maxLength={2000}
          rows={2}
          aria-label="Mesaj la realocare"
        />
      </label>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="reschedule-actions">
        <Button type="submit" variant="primary" small disabled={!chosen || tasks.length === 0} loading={busy}>
          <Icon name="forward" />
          {tasks.length > 1 ? `Realocă ${tasksLabel(tasks.length)}` : 'Realocă'}
        </Button>
      </div>
    </form>
  )
}
