import { useEffect, useState, type FormEvent } from 'react'
import { absenceApi, type Absence } from '../api/absence'
import { ApiError } from '../api/client'
import { formatDay, formatPeriod } from '../lib/dates'
import { rememberPeople } from '../lib/people'
import Button from './ui/Button'
import Panel from './ui/Panel'
import { AwayMark } from './Away'
import Icon from './Icon'
import TargetPicker from './TargetPicker'

const MAX_DAYS = 366

interface Props {
  userId: string
  today: string
  onSessionExpired: () => void
}

/** The user's leave: its period, and who gets the tasks given to them meanwhile. */
export default function AbsencePanel({ userId, today, onSessionExpired }: Props) {
  const [absence, setAbsence] = useState<Absence | null>(null)
  const [from, setFrom] = useState('')
  const [until, setUntil] = useState('')
  const [substituteId, setSubstituteId] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<'save' | 'end' | null>(null)
  const [saved, setSaved] = useState(false)

  function show(loaded: Absence) {
    rememberPeople([loaded.substitute])
    setAbsence(loaded)
    setFrom(loaded.from ?? '')
    setUntil(loaded.until ?? '')
    setSubstituteId(loaded.substitute?.id ?? '')
  }

  useEffect(() => {
    let cancelled = false
    absenceApi
      .get()
      .then((loaded) => {
        if (!cancelled) show(loaded)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca concediul.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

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

  function failed(err: unknown, fallback: string) {
    if (!(err instanceof ApiError)) return setError(fallback)
    if (err.status === 401) return onSessionExpired()
    if (err.fieldErrors.SubstituteId) return setError('Înlocuitorul ales nu mai are un cont activ. Alege pe altcineva.')
    if (err.fieldErrors.Until) return setError(`Un concediu poate avea cel mult ${MAX_DAYS} de zile și nu poate fi deja încheiat.`)
    if (err.fieldErrors.From) return setError('Concediul poate începe cel mult peste un an.')
    setError(fallback)
  }

  async function save(e: FormEvent) {
    e.preventDefault()
    const problem = invalid()
    if (problem) {
      setError(problem)
      return
    }
    setBusy('save')
    try {
      const next = await absenceApi.save(from, until, substituteId || null)
      show(next)
      setError(null)
      setSaved(true)
    } catch (err) {
      failed(err, 'Nu am putut salva concediul.')
    } finally {
      setBusy(null)
    }
  }

  async function end() {
    setBusy('end')
    try {
      const next = await absenceApi.end()
      show(next)
      setError(null)
      setSaved(false)
    } catch (err) {
      failed(err, 'Nu am putut încheia concediul.')
    } finally {
      setBusy(null)
    }
  }

  if (!absence)
    return (
      <Panel title="Concediul meu">
        {error ? (
          <p className="error" role="alert">
            {error}
          </p>
        ) : (
          <p className="muted">Se încarcă…</p>
        )}
      </Panel>
    )

  const isSet = absence.from !== null && absence.until !== null
  const substitute = absence.substitute
  return (
    <>
      <Panel title="Concediul meu">
        <p className="muted">
          În perioada aleasă, task-urile noi care ți se dau ajung direct la înlocuitor, inclusiv cele trimise din Outlook,
          și rămân la el și după ce te întorci. Tu le poți citi, la „Direcționate”. Ce ai deja rămâne la tine.
        </p>
        {isSet && (
          <div className="absence-state">
            <Icon name="umbrella" size={18} />
            <div>
              <b>
                {absence.active
                  ? `Ești în concediu până pe ${formatDay(absence.until!)}`
                  : `Concediu ${formatPeriod(absence.from!, absence.until!)}`}
              </b>
              <span className="muted">
                {!substitute
                  ? 'Fără înlocuitor: task-urile noi rămân la tine, iar cine ți le dă vede că ești în concediu.'
                  : substitute.hasLeft
                    ? `${substitute.displayName} nu mai are cont activ, deci task-urile noi rămân la tine. Alege alt înlocuitor.`
                    : `Task-urile noi ajung la ${substitute.displayName}.`}
              </span>
            </div>
            <Button loading={busy === 'end'} disabled={busy !== null} onClick={() => void end()}>
              {absence.active ? 'M-am întors' : 'Renunță la concediu'}
            </Button>
          </div>
        )}
        {absence.substituteAway && substitute && (
          <p className="absence-warning">
            <Icon name="alert" size={15} />
            <span>
              Și {substitute.displayName} are concediu {formatPeriod(absence.substituteAway.from, absence.substituteAway.until)}. Cât
              lipsiți amândoi, task-urile noi rămân la tine.
            </span>
          </p>
        )}
        <form className="absence-form" onSubmit={save} noValidate>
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
        <p className="muted absence-note">
          Colegii văd perioada și înlocuitorul. Emailurile de la Taskel vin în continuare; le poți opri de la Integrări.
        </p>
      </Panel>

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
