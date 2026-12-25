import type { User } from '../api/auth'
import type { Session } from '../lib/useSession'
import AuthForm from './AuthForm'
import ThemeToggle from './ThemeToggle'
import { Skeleton } from './ui/Skeleton'

interface Props {
  status: Exclude<Session['status'], 'signedIn'>
  onAuthenticated: (user: User) => void
}

/** What is shown to someone who is not signed in, on every page of the application: the sign-in form. */
export default function Welcome({ status, onAuthenticated }: Props) {
  return (
    <div className="welcome">
      <aside className="welcome-brand">
        <div className="sidebar-brand">
          <span className="brand-mark" aria-hidden="true">
            ✓
          </span>
          <span>Taskel</span>
        </div>
        <p className="welcome-tagline">Task-urile tale, organizate ca o conversație.</p>
        <ul className="welcome-points">
          <li>Vederi pentru ce ai de făcut azi, ce urmează și ce a întârziat</li>
          <li>Etichete care funcționează ca niște canale</li>
          <li>Transformi emailurile din Outlook în task-uri și răspunzi când sunt gata</li>
        </ul>
      </aside>
      <main className="welcome-main">
        <ThemeToggle className="welcome-theme-toggle" />
        {status === 'loading' && (
          <output className="auth-form">
            <span className="visually-hidden">Se încarcă…</span>
            <Skeleton width={180} height={26} />
            <Skeleton height={40} />
            <Skeleton height={40} />
            <Skeleton height={42} />
          </output>
        )}
        {status === 'unreachable' && (
          <p className="error" role="alert">
            Nu am putut contacta serverul Taskel. Verifică dacă este pornit.
          </p>
        )}
        {status === 'signedOut' && <AuthForm onAuthenticated={onAuthenticated} />}
      </main>
    </div>
  )
}
