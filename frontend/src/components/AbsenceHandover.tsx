import { useEffect, useState } from 'react'
import { absenceApi, type Handover, type HandoverTask } from '../api/absence'
import { ApiError } from '../api/client'
import { formatDueDate } from '../lib/dates'
import { tasksLabel } from '../lib/text'
import Button from './ui/Button'
import Panel from './ui/Panel'

/** Under a task's title: its project and due date, and why it cannot be handed over. */
function details(task: HandoverTask): string {
  const parts = [task.project, task.dueDate && `termen ${formatDueDate(task.dueDate)}`]
  if (task.blocked === 'outsideProject') parts.push('înlocuitorul nu e în proiect')
  if (task.blocked === 'waitingForAnswers') parts.push('așteaptă răspunsurile colegilor')
  return parts.filter(Boolean).join(' · ')
}

/** The user's open tasks, to choose the ones their substitute takes over. */
export default function AbsenceHandover({ onSessionExpired, onHandedOver }: { onSessionExpired: () => void; onHandedOver: () => void }) {
  const [handover, setHandover] = useState<Handover | null>(null)
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set())
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let cancelled = false
    absenceApi
      .handover()
      .then((loaded) => {
        if (!cancelled) setHandover(loaded)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca task-urile de predat.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  const name = handover?.substitute?.displayName
  const free = handover?.tasks.filter((t) => t.blocked === null) ?? []
  const all = free.length > 0 && free.every((t) => chosen.has(t.id))

  async function give() {
    setBusy(true)
    setError(null)
    setDone(null)
    const count = chosen.size
    try {
      setHandover(await absenceApi.handOver([...chosen]))
      setChosen(new Set())
      setDone(`${count === 1 ? 'Un task a ajuns' : `${tasksLabel(count)} au ajuns`} la ${name}.`)
      onHandedOver()
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return onSessionExpired()
      if (err instanceof ApiError && err.status === 409) {
        setError('Unele task-uri nu mai pot fi predate, așa că nu am predat niciunul. Lista e actualizată; alege din nou.')
        setChosen(new Set())
        absenceApi.handover().then(setHandover).catch(() => {})
      } else setError('Nu am putut preda task-urile.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <Panel title="Predă task-uri deschise">
      {handover && !name ? (
        <p className="muted">Înlocuitorul este și el în concediu acum. Poți preda task-uri după ce se întoarce sau alegând pe altcineva.</p>
      ) : (
        handover && (
          <p className="muted">
            Task-urile alese trec la {name} imediat, chiar dacă încă nu ai plecat, și rămân acolo după ce te întorci. Pe cele
            create de tine le poți lua înapoi oricând, din „Delegate”; pe celelalte le poți citi, la „Direcționate”.
          </p>
        )
      )}
      {!handover && !error && <p className="muted">Se încarcă…</p>}
      {name && handover.tasks.length === 0 && !done && <p className="muted">Nu ai task-uri deschise.</p>}
      {name && handover.tasks.length > 0 && (
        <>
          {free.length > 1 && (
            <label className="handover-all">
              <input type="checkbox" checked={all} onChange={() => setChosen(new Set(all ? [] : free.map((t) => t.id)))} />
              <span>Toate</span>
            </label>
          )}
          <ul className="handover-list">
            {handover.tasks.map((task) => (
              <li key={task.id}>
                <label className={task.blocked ? 'blocked' : undefined}>
                  <input
                    type="checkbox"
                    disabled={task.blocked !== null}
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
        </>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {((name && free.length > 0) || done) && (
        <div className="absence-actions">
          {free.length > 0 && (
            <Button variant="primary" loading={busy} disabled={chosen.size === 0} onClick={() => void give()}>
              {chosen.size === 0 ? 'Predă' : `Predă ${tasksLabel(chosen.size)}`}
            </Button>
          )}
          {done && <output className="saved">{done}</output>}
        </div>
      )}
    </Panel>
  )
}
