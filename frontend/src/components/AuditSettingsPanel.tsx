import { useEffect, useState, type FormEvent } from 'react'
import { adminApi, type AuditSettings } from '../api/admin'
import { ApiError } from '../api/client'
import { countLabel, LOCALE } from '../lib/text'
import { Toggle } from './settings/SettingsFields'
import Button from './ui/Button'
import Panel from './ui/Panel'

type Unit = 'months' | 'years'

const inWords = (months: number) =>
  months % 12 === 0 ? countLabel(months / 12, 'an', 'ani') : countLabel(months, 'lună', 'luni')

/** The day before which entries are deleted, with its year; a shorter month gives its last day, as on the server. */
function cutoff(months: number): string {
  const now = new Date()
  const day = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - months, 1))
  const last = new Date(Date.UTC(day.getUTCFullYear(), day.getUTCMonth() + 1, 0)).getUTCDate()
  day.setUTCDate(Math.min(now.getUTCDate(), last))
  return day.toLocaleDateString(LOCALE, { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' })
}

/** The administrator's setting for how long the audit log is kept. */
export default function AuditSettingsPanel({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [settings, setSettings] = useState<AuditSettings | null>(null)
  const [never, setNever] = useState(false)
  const [value, setValue] = useState('')
  const [unit, setUnit] = useState<Unit>('months')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [saved, setSaved] = useState(false)

  function show(loaded: AuditSettings) {
    const months = loaded.keepMonths ?? loaded.defaultKeepMonths
    const inYears = months % 12 === 0
    setSettings(loaded)
    setNever(loaded.keepMonths === null)
    setValue(String(inYears ? months / 12 : months))
    setUnit(inYears ? 'years' : 'months')
  }

  useEffect(() => {
    let cancelled = false
    adminApi
      .auditSettings()
      .then((loaded) => !cancelled && show(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca setarea pentru jurnal.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  /** What the form asks for: null for never, undefined when the number is not valid. */
  function chosen(): number | null | undefined {
    if (never) return null
    if (!settings || !/^\d+$/.test(value.trim())) return undefined
    const months = Number(value) * (unit === 'years' ? 12 : 1)
    return months >= 1 && months <= settings.maxKeepMonths ? months : undefined
  }

  function edited() {
    setError(null)
    setSaved(false)
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (!settings || saving) return
    const months = chosen()
    if (months === undefined) {
      const max = unit === 'years' ? settings.maxKeepMonths / 12 : settings.maxKeepMonths
      setError(`Introdu un număr întreg între 1 și ${max}.`)
      return
    }
    // A shorter period deletes entries that would have stayed.
    if (
      months !== null &&
      (settings.keepMonths === null || months < settings.keepMonths) &&
      !window.confirm(
        `Păstrezi jurnalul ${inWords(months)}? Înregistrările dinainte de ${cutoff(months)} se vor șterge definitiv, în cel mult o zi. Dacă ai nevoie de ele, exportă-le întâi din Jurnal.`,
      )
    )
      return
    setSaving(true)
    try {
      show(await adminApi.saveAuditSettings(months))
      setError(null)
      setSaved(true)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError('Nu am putut salva perioada.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <Panel title="Jurnal de audit">
      <p className="muted">
        Cât timp se păstrează înregistrările din Jurnal. Cele mai vechi se șterg automat, o dată pe zi, și nu mai pot fi
        recuperate. Schimbarea perioadei apare și ea în jurnal.
      </p>
      {settings && (
        <form className="retention-form" onSubmit={handleSubmit} noValidate>
          <Toggle
            label="Nu se șterg niciodată"
            hint="Dacă bifezi, jurnalul crește fără limită. Conține date personale: verifică dacă ai voie să le păstrezi oricât."
            checked={never}
            onChange={(checked) => {
              setNever(checked)
              edited()
            }}
          />
          <div className="limit-form">
            <label className="field">
              <span>Se păstrează</span>
              <input
                type="number"
                inputMode="numeric"
                min={1}
                step={1}
                value={value}
                disabled={never}
                onChange={(e) => {
                  setValue(e.target.value)
                  edited()
                }}
                aria-label="Cât se păstrează înregistrările"
              />
            </label>
            <label className="field">
              <span>Unitate</span>
              <select
                value={unit}
                disabled={never}
                onChange={(e) => {
                  setUnit(e.target.value as Unit)
                  edited()
                }}
              >
                <option value="months">luni</option>
                <option value="years">ani</option>
              </select>
            </label>
            <Button type="submit" variant="primary" loading={saving} disabled={chosen() === settings.keepMonths}>
              Salvează
            </Button>
            {saved && <output className="saved">Salvat</output>}
          </div>
        </form>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {settings && <p className="muted team-note">Valoarea implicită este {inWords(settings.defaultKeepMonths)}.</p>}
    </Panel>
  )
}
