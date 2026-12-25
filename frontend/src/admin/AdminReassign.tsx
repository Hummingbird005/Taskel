import { useEffect, useState } from 'react'
import { adminApi, type WaitingDepartment } from '../api/admin'
import { ApiError } from '../api/client'
import TeamReassign from '../components/TeamReassign'
import EmptyState from '../components/ui/EmptyState'
import { TaskListSkeleton } from '../components/ui/Skeleton'
import { tasksLabel } from '../lib/text'

interface Props {
  today: string
  onSessionExpired: () => void
}

const NO_DEPARTMENT = ''
const keyOf = (d: WaitingDepartment) => d.department ?? NO_DEPARTMENT

/**
 * What people who moved or left still had open, in every department: to give to anyone. Managers have their own
 * department's; for those without one, and for people without a department, only the administrators can do it.
 */
export default function AdminReassign({ today, onSessionExpired }: Props) {
  const [departments, setDepartments] = useState<WaitingDepartment[] | null>(null)
  const [failed, setFailed] = useState(false)
  const [chosen, setChosen] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    adminApi
      .waitingDepartments()
      .then((loaded) => !cancelled && setDepartments(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setFailed(true)
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  if (failed) {
    return (
      <EmptyState error title="Lista nu a putut fi încărcată">
        Nu am putut încărca task-urile de realocat. Reîncearcă puțin mai târziu.
      </EmptyState>
    )
  }
  if (!departments) return <TaskListSkeleton rows={4} />
  if (departments.length === 0) {
    return (
      <EmptyState icon="checkCircle" title="Nimic de realocat">
        Când cineva se mută în alt departament, pleacă din organizație sau iese dintr-un proiect, task-urile lui deschise
        ajung la managerul departamentului și aici, ca să fie date altcuiva.
      </EmptyState>
    )
  }

  // Those nobody else can give out come first.
  const shown =
    departments.find((d) => keyOf(d) === chosen) ?? departments.find((d) => !d.hasManager && d.count > 0) ?? departments[0]
  return (
    <div className="team">
      <div className="team-head">
        <div>
          <h2>{shown.department ?? 'Fără departament'}</h2>
          <p className="muted">
            {shown.hasManager
              ? 'Le vede și managerul departamentului, în Echipă → De realocat.'
              : 'Nu are un manager: doar administratorii pot da aceste task-uri.'}
          </p>
        </div>
        <label className="team-department">
          <span>Departament</span>
          <select value={keyOf(shown)} onChange={(e) => setChosen(e.target.value)} aria-label="Departament">
            {departments.map((d) => (
              <option key={keyOf(d)} value={keyOf(d)}>
                {d.department ?? 'Fără departament'} · {tasksLabel(d.count)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <TeamReassign
        key={keyOf(shown)}
        department={shown.department}
        members={null}
        today={today}
        onSessionExpired={onSessionExpired}
        onCountChanged={(count) => {
          // The department stays on screen once nothing waits in it, with what was just done.
          setChosen(keyOf(shown))
          setDepartments((prev) => prev && prev.map((d) => (keyOf(d) === keyOf(shown) ? { ...d, count } : d)))
        }}
      />
    </div>
  )
}
