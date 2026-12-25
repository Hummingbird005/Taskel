import { useEffect, useState } from 'react'
import { absenceApi, type Absence } from '../api/absence'
import { ApiError } from '../api/client'
import { formatPeriod } from '../lib/dates'
import AbsenceForm from './AbsenceForm'
import AbsenceHandover from './AbsenceHandover'
import AbsenceSummary from './AbsenceSummary'
import { AwayMark } from './Away'
import Icon from './Icon'
import Panel from './ui/Panel'

interface Props {
  userId: string
  today: string
  onSessionExpired: () => void
  onOpenTask: (id: string) => void
  /** Tasks went to the substitute: the lists are to be read again. */
  onHandedOver: () => void
}

/** The user's leave: its period, who gets the tasks meanwhile, and what they got, on return. */
export default function AbsencePanel({ userId, today, onSessionExpired, onOpenTask, onHandedOver }: Props) {
  const [absence, setAbsence] = useState<Absence | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let cancelled = false
    absenceApi
      .get()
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
  }, [onSessionExpired])

  if (!absence)
    return (
      <Panel title="Concediul meu">
        {failed ? (
          <p className="error" role="alert">
            Nu am putut încărca concediul.
          </p>
        ) : (
          <p className="muted">Se încarcă…</p>
        )}
      </Panel>
    )

  return (
    <>
      {absence.summary && (
        <AbsenceSummary tasks={absence.summary} onOpenTask={onOpenTask} onSeen={setAbsence} onSessionExpired={onSessionExpired} />
      )}
      <Panel title="Concediul meu">
        <p className="muted">
          În perioada aleasă, task-urile noi care ți se dau ajung direct la înlocuitor, inclusiv cele trimise din Outlook,
          și rămân la el și după ce te întorci. Tu le poți citi, la „Direcționate”. Ce ai deja rămâne la tine, dacă nu
          alegi să predai.
        </p>
        <AbsenceForm
          absence={absence}
          userId={userId}
          person={null}
          today={today}
          save={absenceApi.save}
          end={absenceApi.end}
          onChange={setAbsence}
          onSessionExpired={onSessionExpired}
        />
        <p className="muted absence-note">
          Colegii văd perioada și înlocuitorul. Emailurile de la Taskel vin în continuare; le poți opri de la Integrări.
        </p>
      </Panel>

      {absence.substitute && !absence.substitute.hasLeft && (
        <AbsenceHandover key={absence.substitute.id} onSessionExpired={onSessionExpired} onHandedOver={onHandedOver} />
      )}

      {absence.replacing.length > 0 && (
        <Panel title="Înlocuiești">
          <p className="muted">Task-urile noi date acestor colegi în perioada lor de concediu ajung la tine.</p>
          <ul className="absence-replacing">
            {absence.replacing.map((r) => (
              <li key={r.user.id}>
                <Icon name="user" size={15} />
                <span>
                  {r.user.displayName} <AwayMark user={r.user} />
                </span>
                <span className="muted">{formatPeriod(r.from, r.until)}</span>
              </li>
            ))}
          </ul>
        </Panel>
      )}
    </>
  )
}
