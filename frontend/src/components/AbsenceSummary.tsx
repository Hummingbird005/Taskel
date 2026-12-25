import { useState } from 'react'
import { absenceApi, type Absence, type ReturnedTask } from '../api/absence'
import { ApiError } from '../api/client'
import { formatDueDate, formatTimestamp } from '../lib/dates'
import Button from './ui/Button'
import Panel from './ui/Panel'
import Icon from './Icon'

function details(task: ReturnedTask): string {
  const holder = task.group ? `grupul ${task.group}` : task.with?.displayName
  const parts = [
    task.isCompleted
      ? `Finalizat${holder ? ` de ${holder}` : ''}${task.completedAt ? `, ${formatTimestamp(task.completedAt)}` : ''}`
      : `Deschis, la ${holder}`,
    !task.isCompleted && task.dueDate && `termen ${formatDueDate(task.dueDate)}`,
    task.handedOver ? 'predat de tine' : 'venit cât ai lipsit',
  ]
  return parts.filter(Boolean).join(' · ')
}

interface Props {
  tasks: ReturnedTask[]
  onOpenTask: (id: string) => void
  onSeen: (absence: Absence) => void
  onSessionExpired: () => void
}

/** Back from a leave: what reached the substitute, and where each task stands. */
export default function AbsenceSummary({ tasks, onOpenTask, onSeen, onSessionExpired }: Props) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(false)
  const done = tasks.filter((t) => t.isCompleted).length

  async function seen() {
    setBusy(true)
    setError(false)
    try {
      onSeen(await absenceApi.summarySeen())
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(true)
      setBusy(false)
    }
  }

  return (
    <Panel title="Cât ai lipsit">
      <p className="muted">
        Task-urile ajunse la înlocuitor: {tasks.length - done} {tasks.length - done === 1 ? 'deschis' : 'deschise'}, {done}{' '}
        {done === 1 ? 'finalizat' : 'finalizate'}.
      </p>
      <ul className="return-list">
        {tasks.map((task) => (
          <li key={task.id}>
            <button type="button" onClick={() => onOpenTask(task.id)}>
              <Icon name={task.isCompleted ? 'checkCircle' : 'umbrella'} size={16} />
              <span>
                <b>{task.title}</b>
                <small className="muted">{details(task)}</small>
              </span>
            </button>
          </li>
        ))}
      </ul>
      {error && (
        <p className="error" role="alert">
          Nu am putut salva. Încearcă din nou.
        </p>
      )}
      <div className="absence-actions">
        <Button loading={busy} onClick={() => void seen()}>
          Am văzut
        </Button>
      </div>
    </Panel>
  )
}
