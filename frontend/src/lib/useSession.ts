import { useCallback, useEffect, useState } from 'react'
import { authApi, type User } from '../api/auth'

export type Session =
  | { status: 'loading' }
  | { status: 'unreachable' }
  | { status: 'signedOut' }
  | { status: 'signedIn'; user: User }

/** Who is signed in. Taskel and its administration are separate pages with the same session. */
export function useSession() {
  const [session, setSession] = useState<Session>({ status: 'loading' })

  useEffect(() => {
    authApi
      .me()
      .then((user) => setSession(user ? { status: 'signedIn', user } : { status: 'signedOut' }))
      .catch(() => setSession({ status: 'unreachable' }))
  }, [])

  const expired = useCallback(() => setSession({ status: 'signedOut' }), [])

  /** Reads the account again after its role or department was changed. */
  const refreshUser = useCallback(() => {
    authApi
      .me()
      .then((user) => setSession(user ? { status: 'signedIn', user } : { status: 'signedOut' }))
      .catch(() => {
        // Keep the current session; the next request will show any real problem.
      })
  }, [])

  const signedIn = useCallback((user: User) => setSession({ status: 'signedIn', user }), [])

  async function logout() {
    let keycloakLogout: string | null = null
    try {
      keycloakLogout = await authApi.logout()
    } finally {
      // A Keycloak session is ended there too; otherwise the next sign-in would go through without a password.
      if (keycloakLogout) window.location.assign(keycloakLogout)
      else setSession({ status: 'signedOut' })
    }
  }

  return { session, signedIn, expired, refreshUser, logout }
}
