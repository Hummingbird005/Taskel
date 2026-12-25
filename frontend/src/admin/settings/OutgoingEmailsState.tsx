import { useCallback, useEffect, useState } from 'react'
import { adminApi, type FailedEmail, type OutgoingEmails } from '../../api/admin'
import { ApiError } from '../../api/client'
import { formatDateTime } from '../../lib/dates'
import { countLabel } from '../../lib/text'
import Button from '../../components/ui/Button'
import DataTable from '../../components/ui/DataTable'

const REFRESH_MS = 10_000

const notifications = (n: number) => countLabel(n, 'notificare', 'notificări')

/** "1 notificare așteaptă să plece, 3 notificări nu au putut fi trimise." */
function summary({ waiting, failed }: OutgoingEmails): string {
  const parts = [
    waiting > 0 && `${notifications(waiting)} așteaptă să plece`,
    failed > 0 && `${notifications(failed)} ${failed === 1 ? 'nu a putut fi trimisă' : 'nu au putut fi trimise'}`,
  ].filter(Boolean)
  return parts.length > 0 ? `${parts.join(', ')}.` : 'Nicio notificare nu așteaptă și niciuna nu a eșuat în ultimele 7 zile.'
}

/** The notifications that wait, and those given up, with what an administrator can do about them. */
export default function OutgoingEmailsState({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [status, setStatus] = useState<OutgoingEmails | null>(null)
  /** What is being done: to one email, by its id, or to all. */
  const [busy, setBusy] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const failed = useCallback(
    (err: unknown, text: string) => {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(text)
    },
    [onSessionExpired],
  )

  // Those that wait leave on their own, so the numbers are kept fresh while there are any.
  const waiting = (status?.waiting ?? 0) > 0
  useEffect(() => {
    let cancelled = false
    function load() {
      adminApi
        .outgoingEmails()
        .then((loaded) => {
          if (!cancelled) setStatus(loaded)
        })
        .catch((err) => {
          if (!cancelled) failed(err, 'Nu am putut citi starea notificărilor.')
        })
    }
    load()
    const timer = waiting ? window.setInterval(load, REFRESH_MS) : undefined
    return () => {
      cancelled = true
      window.clearInterval(timer)
    }
  }, [waiting, failed])

  async function act(key: string, action: () => Promise<OutgoingEmails>, text: string) {
    setBusy(key)
    setError(null)
    try {
      setStatus(await action())
    } catch (err) {
      failed(err, text)
    } finally {
      setBusy(null)
    }
  }

  const retry = (key: string, ids: number[] | null) =>
    act(key, () => adminApi.retryEmails(ids), 'Notificările nu au putut fi puse din nou la trimis.')

  function discardAll() {
    if (!status) return
    if (!window.confirm(`Renunți la ${notifications(status.failed)}? Ce ștergi nu mai ajunge la destinatar.`)) return
    act('discard-all', () => adminApi.discardEmails(null), 'Notificările nu au putut fi șterse.')
  }

  function discard(email: FailedEmail) {
    act(`discard-${email.id}`, () => adminApi.discardEmails([email.id]), 'Notificarea nu a putut fi ștearsă.')
  }

  if (!status) return error ? <p className="error" role="alert">{error}</p> : null
  const { failedEmails } = status

  return (
    <section className="sync-state" aria-label="Notificări netrimise">
      <h3>Notificări netrimise</h3>
      <p className="muted" role="status">
        {summary(status)}
      </p>
      {status.stuck && <p className="sync-blocked">Notificările nu pleacă de peste o oră. Verifică setările de mai sus cu un email de test.</p>}
      {status.waiting > 0 && status.lastError && (
        <p className="email-reason">
          Ultima eroare: <span>{status.lastError}</span>
        </p>
      )}
      {!status.sending && status.waiting + status.failed > 0 && (
        <p className="muted">Notificările sunt oprite sau lipsește serverul de email: nu se poate trimite nimic acum.</p>
      )}
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}

      {status.waiting + status.failed > 0 && (
        <div className="settings-actions">
          <Button onClick={() => retry('retry-all', null)} loading={busy === 'retry-all'} disabled={!status.sending || busy !== null}>
            {status.failed > 0 ? 'Reîncearcă toate' : 'Reîncearcă acum'}
          </Button>
          {status.failed > 0 && (
            <Button variant="danger" onClick={discardAll} loading={busy === 'discard-all'} disabled={busy !== null}>
              Renunță la cele eșuate
            </Button>
          )}
        </div>
      )}

      {failedEmails.length > 0 && (
        <DataTable label="Notificări care nu au putut fi trimise">
          <thead>
            <tr>
              <th scope="col">Destinatar</th>
              <th scope="col">Motiv</th>
              <th scope="col">
                <span className="visually-hidden">Acțiuni</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {failedEmails.map((e) => (
              <tr key={e.id}>
                <th scope="row">
                  <span className="member-name">
                    {e.name}
                    {e.name !== e.email && <small className="muted">{e.email}</small>}
                    <small className="muted">{formatDateTime(e.createdAt)}</small>
                  </span>
                </th>
                <td data-label="Motiv" className="email-reason">
                  <span>{e.reason ?? 'Nu s-a putut încerca la timp'}</span>
                </td>
                <td>
                  <div className="email-actions">
                    <Button
                      small
                      onClick={() => retry(`retry-${e.id}`, [e.id])}
                      loading={busy === `retry-${e.id}`}
                      disabled={!status.sending || busy !== null}
                      aria-label={`Reîncearcă notificarea pentru ${e.name}`}
                    >
                      Reîncearcă
                    </Button>
                    <Button
                      small
                      variant="danger"
                      onClick={() => discard(e)}
                      loading={busy === `discard-${e.id}`}
                      disabled={busy !== null}
                      aria-label={`Renunță la notificarea pentru ${e.name}`}
                    >
                      Renunță
                    </Button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </DataTable>
      )}
      {status.failed > failedEmails.length && <p className="muted">și încă {status.failed - failedEmails.length}</p>}
      {status.failed > 0 && <p className="muted">Cele eșuate se șterg singure după 7 zile.</p>}
    </section>
  )
}
