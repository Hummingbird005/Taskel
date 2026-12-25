import { useEffect, useState, useSyncExternalStore } from 'react'
import type { User } from '../api/auth'
import Icon, { type IconName } from '../components/Icon'
import SidebarFooter from '../components/SidebarFooter'
import ThemeToggle from '../components/ThemeToggle'
import { sectionOf, type AdminSection } from '../lib/adminLinks'
import { todayIso } from '../lib/dates'
import { useServerProblems } from '../lib/useServerProblems'
import Groups from '../components/Groups'
import AdminProjects from './AdminProjects'
import AdminReassign from './AdminReassign'
import AdminUsers from './AdminUsers'
import AuditLog from './AuditLog'
import ServerState from './ServerState'
import SystemSettings from './SystemSettings'

const SECTIONS: { id: AdminSection; icon: IconName; label: string }[] = [
  { id: 'stare', icon: 'checkCircle', label: 'Stare' },
  { id: 'utilizatori', icon: 'users', label: 'Utilizatori' },
  { id: 'grupuri', icon: 'hand', label: 'Grupuri' },
  { id: 'proiecte', icon: 'folder', label: 'Proiecte' },
  { id: 'realocat', icon: 'forward', label: 'De realocat' },
  { id: 'setari', icon: 'settings', label: 'Setări sistem' },
  { id: 'jurnal', icon: 'clock', label: 'Jurnal' },
]

function useSection(): AdminSection {
  return useSyncExternalStore(
    (changed) => {
      window.addEventListener('hashchange', changed)
      return () => window.removeEventListener('hashchange', changed)
    },
    () => sectionOf(window.location.hash),
  )
}

interface Props {
  user: User
  /** The signed-in account itself was changed (its role or department). */
  onUserChanged: () => void
  onLogout: () => void
  onSessionExpired: () => void
}

/** The administration: its own menu and pages, with nothing of the administrator's own work. */
export default function AdminWorkspace({ user, onUserChanged, onLogout, onSessionExpired }: Props) {
  const section = useSection()
  const problems = useServerProblems()
  const [sidebarOpen, setSidebarOpen] = useState(false)
  const label = SECTIONS.find(({ id }) => id === section)!.label

  useEffect(() => {
    document.title = `${label} · Administrare Taskel`
  }, [label])

  return (
    <div className={sidebarOpen ? 'workspace sidebar-open' : 'workspace'}>
      <nav className="sidebar" aria-label="Administrare">
        <div className="sidebar-brand">
          <span className="brand-mark" aria-hidden="true">
            <Icon name="shield" size={15} />
          </span>
          <span>Administrare</span>
        </div>
        <div className="sidebar-scroll">
          <ul className="nav-list">
            {SECTIONS.map(({ id, icon, label: name }) => (
              <li key={id}>
                <a
                  className={id === section ? 'nav-item active' : 'nav-item'}
                  aria-current={id === section ? 'page' : undefined}
                  href={`#${id}`}
                  onClick={() => setSidebarOpen(false)}
                >
                  <Icon name={icon} />
                  <span className="nav-label">{name}</span>
                  {id === 'stare' && problems.length > 0 && <span className="nav-count danger">{problems.length}</span>}
                </a>
              </li>
            ))}
          </ul>
          <h2 className="nav-heading">Taskel</h2>
          <ul className="nav-list">
            <li>
              <a className="nav-item" href="/">
                <Icon name="arrowLeft" />
                <span className="nav-label">Înapoi la Taskel</span>
              </a>
            </li>
          </ul>
        </div>
        <SidebarFooter user={user} onLogout={onLogout} />
      </nav>
      <button
        type="button"
        className="sidebar-backdrop"
        aria-label="Închide meniul"
        tabIndex={sidebarOpen ? 0 : -1}
        onClick={() => setSidebarOpen(false)}
      />

      <main className="main wide">
        <header className="main-header">
          <button
            type="button"
            className="menu-button"
            aria-label="Deschide meniul"
            aria-expanded={sidebarOpen}
            onClick={() => setSidebarOpen(true)}
          >
            <Icon name="menu" size={20} />
          </button>
          <div className="main-title">
            <h1>{label}</h1>
          </div>
          <ThemeToggle className="header-theme-toggle" />
        </header>
        <div className="main-scroll" key={section}>
          {section === 'stare' && <ServerState problems={problems} onSessionExpired={onSessionExpired} />}
          {section === 'utilizatori' && (
            <AdminUsers user={user} onSessionExpired={onSessionExpired} onOwnAccountChanged={onUserChanged} />
          )}
          {section === 'grupuri' && <Groups everyone onSessionExpired={onSessionExpired} />}
          {section === 'proiecte' && <AdminProjects onSessionExpired={onSessionExpired} />}
          {section === 'realocat' && <AdminReassign today={todayIso()} onSessionExpired={onSessionExpired} />}
          {section === 'setari' && <SystemSettings onSessionExpired={onSessionExpired} />}
          {section === 'jurnal' && <AuditLog today={todayIso()} onSessionExpired={onSessionExpired} />}
        </div>
      </main>
    </div>
  )
}
