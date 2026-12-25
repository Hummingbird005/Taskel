import { useState, type FormEvent } from 'react'
import type { Absence } from '../api/absence'
import { ApiError } from '../api/client'
import { formatDay, formatPeriod } from '../lib/dates'
import { rememberPeople } from '../lib/people'
import Button from './ui/Button'
import Icon from './Icon'
import TargetPicker from './TargetPicker'

const MAX_DAYS = 366

interface Props {
  absence: Absence
  /** Whose leave it is. */
  userId: string
  /** Their name, when a manager sets it for them; null for one's own. */
  person: string | null
  today: string
  save: (from: string, until: string, substituteId: string | null) => Promise<Absence>
  end: () => Promise<Absence>
  onChange: (absence: Absence) => void
  onSessionExpired: () => void
}

/** A leave as it stands, with the button that ends it, and the form that sets or changes it. */
export default function AbsenceForm({ absence, userId, person, today, save, end, onChange, onSessionExpired }: Props) {
  const [from, setFrom] = useState(absence.from ?? '')
  const [until, setUntil] = useState(absence.until ?? '')
  const [substituteId, setSubstituteId] = useState(() => {
    rememberPeople([absence.substitute])
    return absence.substitute?.id ?? ''
  })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<'save' | 'end' | null>(null)
  const [saved, setSaved] = useState(false)

  const isSet = absence.from !== null && absence.until !== null
  const substitute = absence.substitute
  const stay = person ? `rămân la ${person}` : 'rămân la tine'

  function change(setter: (value: string) => void, value: string) {
    setError(null)
    setSaved(false)
    setter(value)
  }

  function invalid(): string | null {
    if (!from || !until) return 'Alege prima și ultima zi de concediu.'
    if (until < from) return 'Ultima zi nu poate fi înaintea primei.'
    if (until < today) return 'Perioada aleasă a trecut deja.'
    return null
  }

  function messageFor(err: unknown, fallback: string): string {
    if (!(err instanceof ApiError)) return fallback
    if (err.fieldErrors.SubstituteId) return 'Înlocuitorul ales nu mai are un cont activ. Alege pe altcineva.'
    if (err.fieldErrors.Until) return `Un concediu poate avea cel mult ${MAX_DAYS} de zile și nu poate fi deja încheiat.`
    if (err.fieldErrors.From) return 'Concediul poate începe cel mult peste un an.'
    return fallback
  }

  async function run(what: 'save' | 'end', call: () => Promise<Absence>, fallback: string) {
    setBusy(what)
    setSaved(false)
    try {
      const next = await call()
      rememberPeople([next.substitute])
      setFrom(next.from ?? '')
      setUntil(next.until ?? '')
      setSubstituteId(next.substitute?.id ?? '')
      setError(null)
      setSaved(what === 'save')
      onChange(next)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(messageFor(err, fallback))
    } finally {
      setBusy(null)
    }
  }

  function submit(e: FormEvent) {
    e.preventDefault()
    const problem = invalid()
    if (problem) setError(problem)
    else void run('save', () => save(from, until, substituteId || null), 'Nu am putut salva concediul.')
  }

  return (
    <>
      {isSet && (
        <div className="absence-state">
          <Icon name="umbrella" size={18} />
          <div>
            <b>
              {absence.active
                ? `${person ? 'În' : 'Ești în'} concediu până pe ${formatDay(absence.until!)}`
                : `Concediu ${formatPeriod(absence.from!, absence.until!)}`}
            </b>
            <span className="muted">
              {!substitute
                ? `Fără înlocuitor: task-urile noi ${stay}, iar cine le dă vede concediul.`
                : substitute.hasLeft
                  ? `${substitute.displayName} nu mai are cont activ, deci task-urile noi ${stay}. Alege alt înlocuitor.`
                  : `Task-urile noi ajung la ${substitute.displayName}.`}
            </span>
          </div>
          <Button loading={busy === 'end'} disabled={busy !== null} onClick={() => void run('end', end, 'Nu am putut încheia concediul.')}>
            {!absence.active ? 'Renunță la concediu' : person ? 'Încheie concediul' : 'M-am întors'}
          </Button>
        </div>
      )}
      {absence.substituteAway && substitute && (
        <p className="absence-warning">
          <Icon name="alert" size={15} />
          <span>
            Și {substitute.displayName} are concediu {formatPeriod(absence.substituteAway.from, absence.substituteAway.until)}. Cât
            lipsesc amândoi, task-urile noi {stay}.
          </span>
        </p>
      )}
      <form className="absence-form" onSubmit={submit} noValidate>
        <div className="absence-days">
          <label className="field">
            <span>Prima zi</span>
            <input type="date" value={from} onChange={(e) => change(setFrom, e.target.value)} />
          </label>
          <label className="field">
            <span>Ultima zi</span>
            <input type="date" value={until} min={from || today} onChange={(e) => change(setUntil, e.target.value)} />
          </label>
        </div>
        <div className="field">
          <span>Înlocuitor (opțional)</span>
          <TargetPicker
            groups={[]}
            exclude={[userId]}
            value={substituteId}
            onChange={(value) => change(setSubstituteId, value)}
            label="Înlocuitor"
            placeholder="Caută o persoană"
          />
          <small className="muted">
            Nu trebuie să confirme, dar află pe email perioada. Un task dintr-un proiect ajunge la înlocuitor doar dacă
            face și el parte din proiect.
          </small>
        </div>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <div className="absence-actions">
          <Button type="submit" variant="primary" loading={busy === 'save'} disabled={busy !== null}>
            {isSet ? 'Salvează modificarea' : 'Setează concediul'}
          </Button>
          {saved && <output className="saved">Salvat</output>}
        </div>
      </form>
    </>
  )
}
