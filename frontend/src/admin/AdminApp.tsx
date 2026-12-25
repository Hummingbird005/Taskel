import { useEffect } from 'react'
import Welcome from '../components/Welcome'
import EmptyState from '../components/ui/EmptyState'
import { reachedAdmin } from '../lib/adminLinks'
import { useSession } from '../lib/useSession'
import AdminWorkspace from './AdminWorkspace'

/** Taskel's administration: its own page, for administrators only, with the same sign-in as Taskel. */
export default function AdminApp() {
  const { session, signedIn, expired, refreshUser, logout } = useSession()
  const reached = session.status === 'signedIn'
  useEffect(() => {
    if (reached) reachedAdmin(window.sessionStorage)
  }, [reached])

  if (session.status !== 'signedIn') return <Welcome status={session.status} onAuthenticated={signedIn} />
  if (session.user.role !== 'admin') {
    return (
      <main className="main">
        <EmptyState
          icon="shield"
          title="Doar pentru administratori"
          action={
            <a className="button primary" href="/">
              Înapoi la Taskel
            </a>
          }
        >
          Contul tău, {session.user.email}, nu are acces la administrarea Taskel.
        </EmptyState>
      </main>
    )
  }
  return (
    <AdminWorkspace
      key={session.user.id}
      user={session.user}
      onUserChanged={refreshUser}
      onLogout={logout}
      onSessionExpired={expired}
    />
  )
}
