import { useCallback, useEffect, useState } from 'react'
import { ApiError } from '../../api/client'
import { integrationsApi, type DirectorySyncChange, type DirectorySyncRun, type DirectorySyncStatus } from '../../api/integrations'
import { formatDateTime } from '../../lib/dates'
import Button from '../../components/ui/Button'
import DataTable from '../../components/ui/DataTable'

const OUTCOME: Record<DirectorySyncRun['outcome'], string> = {
  running: 'În curs',
  succeeded: 'Reușită',
  blocked: 'Oprită de pragul de siguranță',
  failed: 'Eșuată',
}

const REASON: Record<string, string> = {
  missing: 'nu mai există în domeniu',
  disabled: 'cont dezactivat',
  'not-in-group': 'scos din grupul obligatoriu',
}

/** "2 mutați, 1 plecat, 3 actualizați" — or "nicio schimbare". */
function summary(run: DirectorySyncRun): string {
  const parts = [
    run.moved && `${run.moved} ${run.moved === 1 ? 'mutat' : 'mutați'}`,
    run.left && `${run.left} ${run.left === 1 ? 'plecat' : 'plecați'}`,
    run.reactivated && `${run.reactivated} ${run.reactivated === 1 ? 'revenit' : 'reveniți'}`,
    run.updated && `${run.updated} ${run.updated === 1 ? 'actualizat' : 'actualizați'}`,
  ].filter(Boolean)
  if (parts.length === 0) return 'nicio schimbare'
  return run.outcome === 'blocked' ? `găsite, neaplicate: ${parts.join(', ')}` : parts.join(', ')
}

function change(c: DirectorySyncChange): string {
  return c.to ? `${c.name}: ${c.from ?? 'fără departament'} → ${c.to}` : `${c.name}: pleacă (${REASON[c.reason ?? ''] ?? c.reason})`
}

/** The sync's last runs, "Sincronizează acum", and a blocked run's changes with "Aplică totuși". */
export default function DirectorySyncState({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [status, setStatus] = useState<DirectorySyncStatus | null>(null)
  const [busy, setBusy] = useState<'run' | 'force' | null>(null)
  const [error, setError] = useState<string | null>(null)

  const failed = useCallback(
    (err: unknown, lead: string) => {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 409) setError('O sincronizare este deja în curs. Încearcă din nou peste puțin timp.')
      else setError(lead)
    },
    [onSessionExpired],
  )

  const load = useCallback(() => {
    integrationsApi
      .directorySync()
      .then(setStatus)
      .catch((err) => failed(err, 'Nu am putut citi starea sincronizării.'))
  }, [failed])

  useEffect(load, [load])

  async function run(force: boolean) {
    if (
      force &&
      !window.confirm(
        'Aplici toate schimbările găsite? Cei marcați plecați nu se mai pot conecta, iar task-urile lor deschise ajung la manageri.',
      )
    )
      return
    setBusy(force ? 'force' : 'run')
    setError(null)
    try {
      await integrationsApi.runDirectorySync(force)
      load()
    } catch (err) {
      failed(err, 'Sincronizarea nu a putut porni.')
    } finally {
      setBusy(null)
    }
  }

  if (!status) return error ? <p className="error" role="alert">{error}</p> : null
  const last = status.runs[0]

  return (
    <section className="sync-state" aria-label="Starea sincronizării">
      <h3>Starea sincronizării</h3>
      {!status.ready ? (
        <p className="muted">Completează contul de serviciu și parola lui, apoi salvează, ca sincronizarea să poată rula.</p>
      ) : (
        <p className="muted">
          {last ? (
            <>
              Ultima rulare: <strong>{OUTCOME[last.outcome]}</strong>, {formatDateTime(last.startedAt)} — {summary(last)}.{' '}
            </>
          ) : (
            'Nu a rulat încă. '
          )}
          {status.nextRunAt ? `Următoarea: ${formatDateTime(status.nextRunAt)}.` : 'Rularea automată este oprită.'} Pragul de
          siguranță acum: {status.limit} persoane.
        </p>
      )}

      {last?.message && last.outcome !== 'succeeded' && (
        <p className={last.outcome === 'blocked' ? 'sync-blocked' : 'error'} role="status">
          {last.outcome === 'blocked'
            ? `${last.moved + last.left} persoane ar fi mutate sau marcate plecate, peste pragul de ${status.limit}. Nu s-a schimbat nimic.`
            : last.message}
        </p>
      )}
      {last?.outcome === 'blocked' && (
        <ul className="sync-changes">
          {last.changes.slice(0, 30).map((c) => (
            <li key={c.userId}>{change(c)}</li>
          ))}
          {last.moved + last.left > 30 && <li className="muted">și încă {last.moved + last.left - 30}</li>}
        </ul>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}

      <div className="settings-actions">
        <Button onClick={() => run(false)} loading={busy === 'run'} disabled={!status.ready || busy !== null}>
          Sincronizează acum
        </Button>
        {last?.outcome === 'blocked' && (
          <Button variant="danger" onClick={() => run(true)} loading={busy === 'force'} disabled={busy !== null}>
            Aplică totuși
          </Button>
        )}
      </div>

      {status.runs.length > 1 && (
        <DataTable label="Rulări anterioare">
          <thead>
            <tr>
              <th scope="col">Când</th>
              <th scope="col">Rezultat</th>
              <th scope="col">Schimbări</th>
            </tr>
          </thead>
          <tbody>
            {status.runs.map((r) => (
              <tr key={r.id}>
                <th scope="row">
                  <span className="member-name">
                    {formatDateTime(r.startedAt)}
                    <small className="muted">{r.trigger === 'manual' ? (r.startedBy ?? 'manual') : 'automat'}</small>
                  </span>
                </th>
                <td data-label="Rezultat">{OUTCOME[r.outcome]}</td>
                <td data-label="Schimbări">{r.outcome === 'failed' ? '—' : summary(r)}</td>
              </tr>
            ))}
          </tbody>
        </DataTable>
      )}
    </section>
  )
}
