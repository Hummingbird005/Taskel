import { useEffect } from 'react'
import Welcome from './components/Welcome'
import Workspace from './components/Workspace'
import { adminPageFromLink } from './lib/adminLinks'
import { useSession } from './lib/useSession'

export default function App() {
  const { session, signedIn, expired, logout } = useSession()

  const admin = session.status === 'signedIn' && session.user.isAdmin ? session.user : null
  const elsewhere = admin && adminPageFromLink(window.location, window.sessionStorage, admin.role === 'manager')
  useEffect(() => {
    if (elsewhere) window.location.replace(elsewhere)
  }, [elsewhere])

  if (session.status !== 'signedIn') return <Welcome status={session.status} onAuthenticated={signedIn} />
  if (elsewhere) return null
  return (
    <Workspace
      key={session.user.id}
      user={session.user}
      onLogout={logout}
      onSessionExpired={expired}
    />
  )
}
