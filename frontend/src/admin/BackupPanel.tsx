import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { adminApi, type BackupPlan, type BackupProblem, type Backups } from '../api/admin'
import { ApiError } from '../api/client'
import { formatDateTime } from '../lib/dates'
import { DISK_NAMES } from '../lib/disks'
import { countLabel, formatBytes } from '../lib/text'
import Button from '../components/ui/Button'
import DataTable from '../components/ui/DataTable'
import Panel from '../components/ui/Panel'

const RUNNING_REFRESH_MS = 2_000

const PROBLEMS: Record<BackupProblem, string> = {
  'relative-folder': 'Folderul din configurația serverului nu este o cale completă, deci nu se fac copii.',
  folder: 'Folderul pentru copii nu poate fi folosit: lipsește, este plin sau Taskel nu are voie să scrie în el.',
  tools: 'Pe server lipsesc programele PostgreSQL (pg_dump și pg_restore), deci nu se pot face copii.',
  dump: 'Baza de date nu a putut fi copiată.',
  verify: 'Copia făcută nu a putut fi citită înapoi, deci nu a fost păstrată.',
  other: 'A apărut o eroare neașteptată.',
}

const copiesText = (n: number) => countLabel(n, 'copie', 'copii')

/** The plan as typed, so a field can be empty while it is edited. */
type Typed = Record<keyof BackupPlan, string>

const NUMBERS = [
  { key: 'keepDaily', label: 'Copii zilnice', min: 1, max: 90 },
  { key: 'keepWeekly', label: 'Săptămânale', min: 0, max: 104 },
  { key: 'keepMonthly', label: 'Lunare', min: 0, max: 120 },
] as const

const typed = (plan: BackupPlan): Typed => ({
  time: plan.time,
  keepDaily: String(plan.keepDaily),
  keepWeekly: String(plan.keepWeekly),
  keepMonthly: String(plan.keepMonthly),
})

/** When copies are made and how many are kept. */
function PlanForm({ plan, defaults, onSave }: { plan: BackupPlan; defaults: BackupPlan; onSave: (plan: BackupPlan) => Promise<boolean> }) {
  const [values, setValues] = useState(() => typed(plan))
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [saved, setSaved] = useState(false)
  const current = typed(plan)
  const changed = (Object.keys(current) as (keyof BackupPlan)[]).some((key) => values[key].trim() !== current[key])

  function edit(key: keyof BackupPlan, value: string) {
    setValues((prev) => ({ ...prev, [key]: value }))
    setError(null)
    setSaved(false)
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (saving) return
    if (!/^\d{2}:\d{2}$/.test(values.time)) {
      setError('Alege ora la care se face copia.')
      return
    }
    const wrong = NUMBERS.find(({ key, min, max }) => {
      const text = values[key].trim()
      return !/^\d+$/.test(text) || Number(text) < min || Number(text) > max
    })
    if (wrong) {
      setError(`${wrong.label}: introdu un număr întreg între ${wrong.min} și ${wrong.max}.`)
      return
    }
    const next: BackupPlan = {
      time: values.time,
      keepDaily: Number(values.keepDaily),
      keepWeekly: Number(values.keepWeekly),
      keepMonthly: Number(values.keepMonthly),
    }
    const fewer = NUMBERS.some(({ key }) => next[key] < plan[key])
    if (fewer && !window.confirm('Păstrezi mai puține copii? Cele în plus se șterg după următoarea copie reușită.')) return
    setSaving(true)
    if (await onSave(next)) {
      setValues(typed(next))
      setSaved(true)
    } else {
      setError('Nu am putut salva setările copiilor.')
    }
    setSaving(false)
  }

  return (
    <>
      <form className="limit-form backup-form" onSubmit={handleSubmit} noValidate>
        <label className="field">
          <span>Ora</span>
          <input type="time" value={values.time} onChange={(e) => edit('time', e.target.value)} aria-label="Ora copiei zilnice" />
        </label>
        {NUMBERS.map(({ key, label, min, max }) => (
          <label className="field" key={key}>
            <span>{label}</span>
            <input type="number" inputMode="numeric" min={min} max={max} step={1} value={values[key]} onChange={(e) => edit(key, e.target.value)} />
          </label>
        ))}
        <Button type="submit" variant="primary" loading={saving} disabled={!changed}>
          Salvează
        </Button>
        {saved && <output className="saved">Salvat</output>}
      </form>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <p className="muted team-note">
        Ora României. Implicit: {defaults.time}, cu {defaults.keepDaily} copii zilnice, {defaults.keepWeekly} săptămânale și{' '}
        {defaults.keepMonthly} lunare. Nicio copie nu se șterge în primele două zile.
      </p>
    </>
  )
}

/** The backups of the database and files: the plan, the copies there are, and one on request. */
export default function BackupPanel({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [backups, setBackups] = useState<Backups | null>(null)
  const [starting, setStarting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const failed = useCallback(
    (err: unknown, text: string) => {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(text)
    },
    [onSessionExpired],
  )

  const running = backups?.running ?? false
  useEffect(() => {
    let cancelled = false
    function load() {
      adminApi
        .backups()
        .then((loaded) => {
          if (cancelled) return
          setBackups(loaded)
          setError(null)
        })
        .catch((err) => {
          if (!cancelled) failed(err, 'Nu am putut citi starea copiilor de siguranță.')
        })
    }
    load()
    const timer = running ? window.setInterval(load, RUNNING_REFRESH_MS) : undefined
    return () => {
      cancelled = true
      window.clearInterval(timer)
    }
  }, [running, failed])

  async function start() {
    setStarting(true)
    setError(null)
    try {
      setBackups(await adminApi.startBackup())
    } catch (err) {
      failed(
        err,
        err instanceof ApiError && err.status === 409 ? 'O copie este deja în lucru.' : 'Copia nu a putut fi pornită.',
      )
    } finally {
      setStarting(false)
    }
  }

  async function save(plan: BackupPlan): Promise<boolean> {
    try {
      setBackups(await adminApi.saveBackupPlan(plan))
      return true
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      return false
    }
  }

  const newest = backups?.copies[0]
  return (
    <Panel title="Copii de siguranță">
      <p className="muted">
        În fiecare zi, Taskel copiază baza de date și fișierele atașate în folderul ales pe server, apoi verifică dacă noua
        copie poate fi citită. Copiile nu se pot descărca sau restaura de aici.
      </p>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {backups && !backups.folder && (
        <p className="sync-blocked">
          Copiile automate sunt oprite: pe server nu este ales un folder. Setează <code>Backup__Path</code> în configurația
          serverului, apoi repornește Taskel.
        </p>
      )}
      {backups?.folder && (
        <>
          <p className="muted backup-folder">
            Folderul: <code>{backups.folder}</code>
          </p>
          <PlanForm plan={backups.plan} defaults={backups.defaultPlan} onSave={save} />

          <section className="sync-state" aria-label="Copiile făcute">
            <h3>Copiile făcute</h3>
            <p className="muted" role="status">
              {running
                ? 'Se face o copie acum…'
                : newest
                  ? `Ultima copie: ${formatDateTime(newest.at)}.`
                  : 'Nu există încă nicio copie.'}{' '}
              {!running && !backups.problem && backups.nextAt && `Următoarea copie zilnică: ${formatDateTime(backups.nextAt)}.`}
            </p>
            {backups.problem && <p className="sync-blocked">{PROBLEMS[backups.problem]}</p>}
            {backups.lastFailure && !running && (
              <>
                {backups.lastFailure.problem !== backups.problem && (
                  <p className="sync-blocked">
                    Copia din {formatDateTime(backups.lastFailure.at)} nu a reușit. {PROBLEMS[backups.lastFailure.problem]}
                  </p>
                )}
                <p className="email-reason">
                  Mesajul serverului: <span>{backups.lastFailure.detail}</span>
                </p>
              </>
            )}
            {backups.disks.map((disk) => (
              <p key={disk.kind} className={disk.isLow ? 'sync-blocked' : 'muted'}>
                {disk.isLow ? 'Se termină spațiul pe ' : 'Spațiu liber pe '}
                {DISK_NAMES[disk.kind]}: {disk.isLow && 'mai sunt liberi '}
                {formatBytes(disk.freeBytes)} din {formatBytes(disk.totalBytes)}.
              </p>
            ))}
            <div className="settings-actions">
              <Button onClick={start} loading={starting || running} disabled={starting || running}>
                Fă o copie acum
              </Button>
            </div>

            {backups.copies.length > 0 && (
              <DataTable label="Copii de siguranță">
                <thead>
                  <tr>
                    <th scope="col">Data</th>
                    <th scope="col">Baza de date</th>
                    <th scope="col">Fișiere</th>
                  </tr>
                </thead>
                <tbody>
                  {backups.copies.map((copy) => (
                    <tr key={copy.name}>
                      <th scope="row">
                        <span className="member-name">
                          {formatDateTime(copy.at)}
                          {copy.manual && <small className="muted">pornită manual</small>}
                        </span>
                      </th>
                      <td data-label="Baza de date">{formatBytes(copy.databaseBytes)}</td>
                      <td data-label="Fișiere">
                        <span className="member-name">
                          {copy.files === 0 ? 'niciunul' : `${copy.files} (${formatBytes(copy.fileBytes)})`}
                          {copy.missingFiles > 0 && (
                            <small className="token-expiring">
                              {countLabel(copy.missingFiles, 'fișier lipsea', 'fișiere lipseau')} de pe server
                            </small>
                          )}
                        </span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </DataTable>
            )}
            {backups.copies.length > 1 && (
              <p className="muted">
                {copiesText(backups.copies.length)}. Fișierele se păstrează o singură dată, chiar dacă apar în mai multe copii.
              </p>
            )}
          </section>
        </>
      )}
    </Panel>
  )
}
