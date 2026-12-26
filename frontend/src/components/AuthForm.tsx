import Button from './ui/Button'
import { useEffect, useState, type FormEvent } from 'react'
import { authApi, DEFAULT_AUTH_OPTIONS, KEYCLOAK_LOGIN_URL, type AuthOptions, type User } from '../api/auth'
import { ApiError } from '../api/client'
import { returnToAdminAfterSignIn } from '../lib/adminLinks'
import { firstError, validateDirectoryUsername, validateEmail, validatePassword } from '../lib/validation'

/** How the user is signing in: a domain account, a local account, creating one, or creating the administrator's. */
type Mode = 'directory' | 'login' | 'register' | 'setup'

const TITLES: Record<Mode, string> = {
  directory: 'Conectează-te la Taskel',
  login: 'Conectează-te la Taskel',
  register: 'Creează-ți contul',
  setup: 'Contul de administrator',
}

const DEACTIVATED =
  'Contul tău a fost dezactivat, pentru că figurezi ca plecat din organizație. Dacă e o greșeală, anunță un administrator.'

function errorText(err: unknown, mode: Mode): string {
  if (!(err instanceof ApiError)) return 'Nu am putut contacta serverul Taskel.'
  switch (err.status) {
    case 401:
      return mode === 'directory' ? 'Nume de utilizator sau parolă greșită.' : 'Email sau parolă greșită.'
    case 409:
      return mode === 'directory'
        ? 'Adresa de email a acestui cont este folosită deja de alt cont de domeniu în Taskel.'
        : 'Există deja un cont cu acest email.'
    case 429:
      if (err.type === 'account-locked')
        return 'Prea multe parole greșite pentru acest cont. Încearcă din nou peste 15 minute.'
      return 'Prea multe încercări de conectare. Așteaptă un minut și încearcă din nou.'
    case 503:
      return 'Active Directory nu este disponibil acum. Încearcă din nou mai târziu.'
    case 403:
      if (mode === 'setup') return 'Codul de instalare este greșit sau adresa nu este a unui administrator din configurația serverului.'
      return mode === 'register' ? 'Nu poți crea un cont cu această adresă. Cere ajutorul unui administrator.' : DEACTIVATED
    case 400:
      return mode === 'register' || mode === 'setup'
        ? 'Verifică adresa de email și parola (cel puțin 8 caractere).'
        : 'Verifică datele introduse.'
    default:
      return 'A apărut o eroare. Încearcă din nou.'
  }
}

/** Why the server sent the browser back from Keycloak without a session (the `loginError` parameter). */
const KEYCLOAK_ERRORS: Record<string, string> = {
  keycloak: 'Conectarea cu Keycloak nu a reușit. Încearcă din nou.',
  'keycloak-cancelled': 'Conectarea cu Keycloak a fost anulată.',
  'keycloak-no-email': 'Contul tău din Keycloak nu are o adresă de email validă. Cere-i administratorului să o completeze.',
  'keycloak-email-taken':
    'Adresa de email a contului tău din Keycloak este folosită deja în Taskel de un cont de domeniu sau de alt cont Keycloak.',
  'keycloak-email-unverified':
    'Adresa ta trebuie să fie verificată în Keycloak: aparține unui cont local sau unui administrator Taskel. Anunță administratorul.',
  'keycloak-role': 'Contul tău din Keycloak nu are acces la Taskel. Cere-i administratorului rolul necesar.',
  'account-deactivated': DEACTIVATED,
}

/** The sign-in error the server put in the address, as a sentence. */
function readLoginError(): string | null {
  const code = new URLSearchParams(window.location.search).get('loginError')
  if (!code) return null
  return KEYCLOAK_ERRORS[code] ?? KEYCLOAK_ERRORS.keycloak
}

/** Removes the error from the address, so a reload does not show it again. */
function clearLoginError() {
  const params = new URLSearchParams(window.location.search)
  if (!params.has('loginError')) return
  params.delete('loginError')
  const url = new URL(window.location.href)
  url.search = params.toString()
  window.history.replaceState(null, '', url)
}

/** Signs in, or creates the local account, as the chosen mode says. */
function signIn(mode: Mode, name: string, password: string, setupCode: string): Promise<User> {
  if (mode === 'setup') return authApi.register(name, password, setupCode)
  if (mode === 'directory') return authApi.loginDirectory(name, password)
  return mode === 'register' ? authApi.register(name, password) : authApi.login(name, password)
}

export default function AuthForm({ onAuthenticated }: { onAuthenticated: (user: User) => void }) {
  const [options, setOptions] = useState<AuthOptions>(DEFAULT_AUTH_OPTIONS)
  const [mode, setMode] = useState<Mode>('login')
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [setupCode, setSetupCode] = useState('')
  const [error, setError] = useState<string | null>(readLoginError)
  const [submitting, setSubmitting] = useState(false)
  const [redirecting, setRedirecting] = useState(false)

  useEffect(clearLoginError, [])

  useEffect(() => {
    let cancelled = false
    authApi
      .options()
      .then((loaded) => {
        if (cancelled) return
        setOptions(loaded)
        // A domain account is the usual way in when the directory is connected.
        if (loaded.activeDirectory) setMode('directory')
      })
      .catch(() => {
        // Keep the defaults: local sign-in still works without knowing the options.
      })
    return () => {
      cancelled = true
    }
  }, [])

  const isDirectory = mode === 'directory'
  const isSetup = mode === 'setup'
  const isRegister = mode === 'register' || isSetup

  function switchMode(next: Mode) {
    setMode(next)
    setIdentifier('')
    setPassword('')
    setSetupCode('')
    setError(null)
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    const invalid = firstError(
      isDirectory ? validateDirectoryUsername(identifier) : validateEmail(identifier),
      validatePassword(password, isRegister),
      isSetup && !setupCode.trim() ? 'Introdu codul de instalare.' : null,
    )
    if (invalid) {
      setError(invalid)
      return
    }

    setSubmitting(true)
    setError(null)
    try {
      const name = identifier.trim()
      onAuthenticated(await signIn(mode, name, password, setupCode.trim()))
    } catch (err) {
      setError(errorText(err, mode))
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <form onSubmit={handleSubmit} className="auth-form" noValidate>
      <h2>{TITLES[mode]}</h2>

      {options.keycloak && !isRegister && (
        <>
          <a
            className={`button primary sso-button${redirecting ? ' is-loading' : ''}`}
            href={KEYCLOAK_LOGIN_URL}
            onClick={() => {
              returnToAdminAfterSignIn(window.location, window.sessionStorage)
              setRedirecting(true)
            }}
            aria-busy={redirecting || undefined}
          >
            Conectează-te cu {options.keycloakName ?? 'Keycloak'}
          </a>
          <p className="auth-divider">
            <span>sau</span>
          </p>
        </>
      )}

      {options.activeDirectory && !isRegister && (
        <div className="auth-tabs" role="tablist" aria-label="Tipul contului">
          <button type="button" role="tab" aria-selected={isDirectory} onClick={() => switchMode('directory')}>
            Cont de domeniu
          </button>
          <button type="button" role="tab" aria-selected={!isDirectory} onClick={() => switchMode('login')}>
            Cont local
          </button>
        </div>
      )}

      {isDirectory ? (
        <label>
          <span>Utilizator</span>
          <input
            value={identifier}
            onChange={(e) => setIdentifier(e.target.value)}
            autoComplete="username"
            autoCapitalize="none"
            spellCheck={false}
            maxLength={128}
            placeholder="ion.popescu"
          />
          <small className="muted">
            Contul tău de Windows{options.activeDirectoryDomain && <> din domeniul {options.activeDirectoryDomain}</>}.
          </small>
        </label>
      ) : (
        <label>
          <span>Email</span>
          <input
            type="email"
            value={identifier}
            onChange={(e) => setIdentifier(e.target.value)}
            autoComplete="email"
            maxLength={254}
          />
        </label>
      )}

      <label>
        <span>Parolă</span>
        <input
          type="password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          autoComplete={isRegister ? 'new-password' : 'current-password'}
          maxLength={256}
        />
        {isRegister && <small className="muted">Cel puțin 8 caractere.</small>}
      </label>

      {isSetup && (
        <label>
          <span>Cod de instalare</span>
          <input
            type="password"
            value={setupCode}
            onChange={(e) => setSetupCode(e.target.value)}
            autoComplete="off"
            maxLength={256}
          />
          <small className="muted">Valoarea Auth__SetupCode din configurația serverului.</small>
        </label>
      )}

      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}

      <Button type="submit" variant="primary" loading={submitting}>
        {isRegister ? 'Creează contul' : 'Conectare'}
      </Button>

      {isRegister ? (
        <p className="muted">
          Ai deja un cont?{' '}
          <button type="button" className="link" onClick={() => switchMode(options.activeDirectory ? 'directory' : 'login')}>
            Conectează-te
          </button>
        </p>
      ) : (
        <>
          {!isDirectory && options.localRegistration && (
            <p className="muted">
              Nu ai încă un cont?{' '}
              <button type="button" className="link" onClick={() => switchMode('register')}>
                Creează unul
              </button>
            </p>
          )}
          {!isDirectory && options.adminSetup && (
            <p className="muted">
              Instalezi Taskel?{' '}
              <button type="button" className="link" onClick={() => switchMode('setup')}>
                Creează contul de administrator
              </button>
            </p>
          )}
        </>
      )}
    </form>
  )
}
