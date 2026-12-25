import { useEffect, useState } from 'react'
import { adminApi, type TokenSettings } from '../api/admin'
import { ApiError } from '../api/client'
import { periodInWords } from '../lib/text'
import PeriodForm from './settings/PeriodForm'
import Panel from '../components/ui/Panel'

/** The administrator's setting for how long API tokens work. */
export default function TokenSettingsPanel({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [settings, setSettings] = useState<TokenSettings | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    adminApi
      .tokenSettings()
      .then((loaded) => !cancelled && setSettings(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca setarea pentru token-uri.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  return (
    <Panel title="Token-uri API">
      <p className="muted">
        Cât timp este valabil un token API, cu care se conectează Outlook. Fiecare utilizator și-l poate prelungi din
        Integrări, fără să schimbe ceva în Outlook. Un token expirat se șterge după 30 de zile.
      </p>
      {settings && (
        <PeriodForm
          months={settings.validMonths}
          defaultMonths={settings.defaultValidMonths}
          maxMonths={settings.maxValidMonths}
          neverLabel="Nu expiră niciodată"
          neverHint="Dacă bifezi, un token uitat pe un calculator vechi merge până îl revocă cineva. Token-urile care au deja o dată o păstrează până sunt prelungite."
          label="Valabil"
          numberLabel="Cât este valabil un token"
          confirmShorter={(months) =>
            `Token-urile vor fi valabile ${periodInWords(months)}? Cele existente care au mai mult se scurtează și ele la ${periodInWords(months)}, începând de azi.`
          }
          onSave={async (months) => setSettings(await adminApi.saveTokenSettings(months))}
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
