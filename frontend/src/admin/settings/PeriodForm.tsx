import { useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client'
import { periodInWords } from '../../lib/text'
import Button from '../../components/ui/Button'
import { Toggle } from './SettingsFields'

type Unit = 'months' | 'years'

interface Props {
  /** The period in force; null for never. */
  months: number | null
  defaultMonths: number
  maxMonths: number
  /** What "never" is called here, and what it costs. */
  neverLabel: string
  neverHint: string
  label: string
  /** The number's name for a screen reader. */
  numberLabel: string
  /** What to ask before a shorter period is saved. */
  confirmShorter: (months: number) => string
  /** Saves the period; what is in force then comes back as `months`. */
  onSave: (months: number | null) => Promise<void>
  onSessionExpired: () => void
}

const inUnits = (months: number): [string, Unit] =>
  months % 12 === 0 ? [String(months / 12), 'years'] : [String(months), 'months']

/** A period of months or years, or never, for the settings that need one. */
export default function PeriodForm(props: Props) {
  const { months: current, defaultMonths, maxMonths, onSave, onSessionExpired } = props
  const [never, setNever] = useState(current === null)
  const [value, setValue] = useState(() => inUnits(current ?? defaultMonths)[0])
  const [unit, setUnit] = useState<Unit>(() => inUnits(current ?? defaultMonths)[1])
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [saved, setSaved] = useState(false)

  /** What the form asks for: null for never, undefined when the number is not valid. */
  function chosen(): number | null | undefined {
    if (never) return null
    if (!/^\d+$/.test(value.trim())) return undefined
    const months = Number(value) * (unit === 'years' ? 12 : 1)
    return months >= 1 && months <= maxMonths ? months : undefined
  }

  function edited() {
    setError(null)
    setSaved(false)
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (saving) return
    const months = chosen()
    if (months === undefined) {
      const max = unit === 'years' ? maxMonths / 12 : maxMonths
      setError(`Introdu un număr întreg între 1 și ${max}.`)
      return
    }
    if (months !== null && (current === null || months < current) && !window.confirm(props.confirmShorter(months))) return
    setSaving(true)
    try {
      await onSave(months)
      const [shownValue, shownUnit] = inUnits(months ?? defaultMonths)
      setValue(shownValue)
      setUnit(shownUnit)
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
    <>
      <form className="retention-form" onSubmit={handleSubmit} noValidate>
        <Toggle
          label={props.neverLabel}
          hint={props.neverHint}
          checked={never}
          onChange={(checked) => {
            setNever(checked)
            edited()
          }}
        />
        <div className="limit-form">
          <label className="field">
            <span>{props.label}</span>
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
              aria-label={props.numberLabel}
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
          <Button type="submit" variant="primary" loading={saving} disabled={chosen() === current}>
            Salvează
          </Button>
          {saved && <output className="saved">Salvat</output>}
        </div>
      </form>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <p className="muted team-note">Valoarea implicită este {periodInWords(defaultMonths)}.</p>
    </>
  )
}
