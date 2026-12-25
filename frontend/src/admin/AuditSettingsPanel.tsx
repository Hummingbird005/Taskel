import { useEffect, useState } from 'react'
import { adminApi, type AuditSettings } from '../api/admin'
import { ApiError } from '../api/client'
import { LOCALE, periodInWords } from '../lib/text'
import PeriodForm from './settings/PeriodForm'
import Panel from '../components/ui/Panel'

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
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    adminApi
      .auditSettings()
      .then((loaded) => !cancelled && setSettings(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca setarea pentru jurnal.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  return (
    <Panel title="Jurnal de audit">
      <p className="muted">
        Cât timp se păstrează înregistrările din Jurnal. Cele mai vechi se șterg automat, o dată pe zi, și nu mai pot fi
        recuperate. Schimbarea perioadei apare și ea în jurnal.
      </p>
      {settings && (
        <PeriodForm
          months={settings.keepMonths}
          defaultMonths={settings.defaultKeepMonths}
          maxMonths={settings.maxKeepMonths}
          neverLabel="Nu se șterg niciodată"
          neverHint="Dacă bifezi, jurnalul crește fără limită. Conține date personale: verifică dacă ai voie să le păstrezi oricât."
          label="Se păstrează"
          numberLabel="Cât se păstrează înregistrările"
          confirmShorter={(months) =>
            `Păstrezi jurnalul ${periodInWords(months)}? Înregistrările dinainte de ${cutoff(months)} se vor șterge definitiv, în cel mult o zi. Dacă ai nevoie de ele, exportă-le întâi din Jurnal.`
          }
          onSave={async (months) => setSettings(await adminApi.saveAuditSettings(months))}
          onSessionExpired={onSessionExpired}
        />
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </Panel>
  )
}
