import { useEffect, useRef, useState } from 'react'
import type { Absence } from '../api/absence'
import { ApiError } from '../api/client'
import { teamApi } from '../api/team'
import type { UserSummary } from '../api/users'
import AbsenceForm from './AbsenceForm'
import Icon from './Icon'

interface Props {
  member: UserSummary
  today: string
  onSessionExpired: () => void
  /** The leave was set, changed or ended. */
  onChanged: () => void
  onClose: () => void
}

/** The leave of someone in the manager's department, for when they cannot set it themselves. */
export default function MemberAbsenceDialog({ member, today, onSessionExpired, onChanged, onClose }: Props) {
  const dialog = useRef<HTMLDialogElement>(null)
  const [absence, setAbsence] = useState<Absence | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    const element = dialog.current
    if (element && !element.open) element.showModal()
  }, [])

  useEffect(() => {
    let cancelled = false
    teamApi
      .memberAbsence(member.id)
      .then((loaded) => {
        if (!cancelled) setAbsence(loaded)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setFailed(true)
      })
    return () => {
      cancelled = true
    }
  }, [member.id, onSessionExpired])

  return (
    <dialog ref={dialog} className="task-dialog absence-dialog" aria-labelledby="member-absence-title" onClose={onClose}>
      <header className="task-dialog-head">
        <h2 id="member-absence-title">Concediu: {member.displayName}</h2>
        <button type="button" className="dialog-close" onClick={() => dialog.current?.close()} aria-label="Închide">
          <Icon name="close" />
        </button>
      </header>
      <div className="absence-dialog-body">
        <p className="muted">
          Pentru când persoana nu își poate seta singură concediul. Primește un email și poate schimba ce ai ales.
          Task-urile pe care le are deja rămân la ea; le poți da altcuiva cu „Realocă task-uri”.
        </p>
        {failed && (
          <p className="error" role="alert">
            Nu am putut încărca concediul.
          </p>
        )}
        {!absence && !failed && <p className="muted">Se încarcă…</p>}
        {absence && (
          <AbsenceForm
            absence={absence}
            userId={member.id}
            person={member.displayName}
            today={today}
            save={(from, until, substituteId) => teamApi.saveMemberAbsence(member.id, from, until, substituteId)}
            end={() => teamApi.endMemberAbsence(member.id)}
            onChange={(next) => {
              setAbsence(next)
              onChanged()
            }}
            onSessionExpired={onSessionExpired}
          />
        )}
      </div>
    </dialog>
  )
}
