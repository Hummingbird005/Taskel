import { useEffect, useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../api/client'
import Button from './ui/Button'
import Panel from './ui/Panel'
import { tokensApi, type ApiToken, type CreatedApiToken } from '../api/tokens'
import { formatTimestamp as formatDate } from '../lib/dates'
import { expiresIn, expiresSoon } from '../lib/tokens'
import { validateTokenName } from '../lib/validation'

export default function Integrations({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [tokens, setTokens] = useState<ApiToken[]>([])
  const [name, setName] = useState('Outlook')
  const [created, setCreated] = useState<CreatedApiToken | null>(null)
  const [copied, setCopied] = useState(false)
  const [extending, setExtending] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [attention, setAttention] = useState(false)
  const list = useRef<HTMLUListElement>(null)

  function handleFailure(err: unknown, fallback: string) {
    if (err instanceof ApiError && err.status === 401) onSessionExpired()
    else setError(fallback)
  }

  useEffect(() => {
    tokensApi
      .list()
      .then((loaded) => {
        setTokens(loaded)
        setAttention(loaded.some((t) => t.expired || expiresSoon(t.expiresAt)))
      })
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca token-urile API.')
      })
  }, [onSessionExpired])

  // Whoever has a token to extend, as the warnings say, sees it at once: the list is below the Outlook steps.
  useEffect(() => {
    if (attention) list.current?.scrollIntoView({ block: 'center' })
  }, [attention])

  async function create(e: FormEvent) {
    e.preventDefault()
    const trimmed = name.trim()
    const invalid = validateTokenName(trimmed)
    if (invalid) {
      setError(invalid)
      return
    }
    try {
      const token = await tokensApi.create(trimmed)
      setCreated(token)
      setCopied(false)
      setTokens((prev) => [...prev, { ...token, lastUsedAt: null, expired: false }])
      setError(null)
    } catch (err) {
      handleFailure(
        err,
        err instanceof ApiError && err.status === 400
          ? 'Poți avea cel mult 10 token-uri API. Revocă unul mai întâi.'
          : 'Nu am putut crea token-ul.',
      )
    }
  }

  async function extend(token: ApiToken) {
    setExtending(token.id)
    try {
      const extended = await tokensApi.extend(token.id)
      setTokens((prev) => prev.map((t) => (t.id === token.id ? extended : t)))
      setError(null)
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) {
        setTokens((prev) => prev.filter((t) => t.id !== token.id))
        setError('Token-ul nu mai există: a fost revocat sau a expirat de mult. Creează altul.')
      } else handleFailure(err, 'Nu am putut prelungi token-ul.')
    } finally {
      setExtending(null)
    }
  }

  async function revoke(token: ApiToken) {
    if (!window.confirm(`Revoci „${token.name}”? Tot ce folosește acest token nu va mai funcționa.`)) return
    try {
      await tokensApi.revoke(token.id)
      setTokens((prev) => prev.filter((t) => t.id !== token.id))
      if (created?.id === token.id) setCreated(null)
    } catch (err) {
      handleFailure(err, 'Nu am putut revoca token-ul.')
    }
  }

  async function copy() {
    if (!created) return
    try {
      await navigator.clipboard.writeText(created.token)
      setCopied(true)
    } catch {
      setCopied(false)
      setError('Nu am putut copia automat. Selectează token-ul și copiază-l manual.')
    }
  }

  return (
    <Panel title="Outlook">
      <p className="muted">
        Trimite emailuri din Outlook în Taskel, ca task-uri: pentru tine, pentru colegi sau pentru un grup, cu
        indicații. Ai două variante; amândouă folosesc un token API creat mai jos.
      </p>
      <div className="outlook-options">
        <div className="outlook-option">
          <h3>Add-in Outlook (recomandat)</h3>
          <p className="muted">
            Un panou lângă email, în Outlook pentru Windows (clasic și nou), pe web și pe Mac. Fără macro-uri.
          </p>
          <ol>
            <li>Descarcă manifestul de mai jos.</li>
            <li>
              În Outlook: <b>Get Add-ins</b> (sau <b>Apps</b>) → <b>My add-ins</b> → <b>Add a custom add-in</b> →{' '}
              <b>Add from file</b> și alege fișierul. Administratorul îl poate instala pentru toată firma.
            </li>
            <li>Deschide un email, apasă <b>Trimite în Taskel</b> și lipește token-ul API la prima folosire.</li>
          </ol>
          <a className="button primary" href="/api/outlook/manifest.xml" download="taskel-outlook.xml">
            Descarcă manifestul
          </a>
        </div>
        <div className="outlook-option">
          <h3>Macro VBA</h3>
          <p className="muted">
            Doar pentru Outlook clasic pe Windows. Fișierele sunt în <code>integrations/outlook</code> din
            repository-ul Taskel; macro-ul îți cere token-ul la configurare.
          </p>
        </div>
      </div>
      <h3>Token-uri API</h3>

      <form onSubmit={create} className="token-form">
        <input
          value={name}
          onChange={(e) => setName(e.target.value)}
          placeholder="Numele token-ului, de ex. Outlook"
          maxLength={50}
          aria-label="Numele token-ului"
        />
        <button type="submit" className="button primary" disabled={!name.trim()}>
          Token nou
        </button>
      </form>

      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}

      {created && (
        <output className="new-token">
          <p>
            <strong>Copiază acum acest token.</strong> Nu va mai fi afișat.
          </p>
          <div className="token-value">
            <code>{created.token}</code>
            <button type="button" className="button ghost" onClick={copy}>
              {copied ? 'Copiat' : 'Copiază'}
            </button>
          </div>
        </output>
      )}

      {tokens.length === 0 ? (
        <p className="muted">Niciun token API încă.</p>
      ) : (
        <ul className="token-list" ref={list}>
          {tokens.map((token) => (
            <li key={token.id}>
              <div>
                <span className="token-name">{token.name}</span>
                <small className="muted">
                  Creat pe {formatDate(token.createdAt)} ·{' '}
                  {token.lastUsedAt ? `folosit ultima dată pe ${formatDate(token.lastUsedAt)}` : 'nefolosit'}
                </small>
                {token.expired ? (
                  <small className="token-expired">
                    Expirat pe {formatDate(token.expiresAt!)}: nu mai funcționează până nu îl prelungești
                  </small>
                ) : expiresSoon(token.expiresAt) ? (
                  <small className="token-expiring">
                    Expiră {expiresIn(token.expiresAt!)}, pe {formatDate(token.expiresAt!)}: prelungește-l ca să funcționeze și după
                  </small>
                ) : (
                  <small className="muted">
                    {token.expiresAt ? `Expiră pe ${formatDate(token.expiresAt)}` : 'Nu expiră'}
                  </small>
                )}
              </div>
              <div className="token-actions">
                {token.expiresAt && (
                  <Button
                    onClick={() => extend(token)}
                    loading={extending === token.id}
                    aria-label={`Prelungește token-ul ${token.name}`}
                  >
                    Prelungește
                  </Button>
                )}
                <Button onClick={() => revoke(token)} aria-label={`Revocă token-ul ${token.name}`}>
                  Revocă
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
