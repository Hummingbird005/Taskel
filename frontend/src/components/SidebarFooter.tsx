import type { User } from '../api/auth'
import Icon from './Icon'
import ThemePicker from './ThemePicker'

/** The end of the sidebar: the theme, who is signed in, and the way out. */
export default function SidebarFooter({ user, onLogout }: { user: User; onLogout: () => void }) {
  return (
    <>
      <ThemePicker />
      <div className="sidebar-user">
        <span className="avatar" aria-hidden="true">
          {user.displayName.charAt(0).toUpperCase()}
        </span>
        <span className="sidebar-email" title={user.email}>
          {user.displayName}
          {user.department && <small>{user.department}</small>}
        </span>
        <button type="button" className="sidebar-icon-button" onClick={onLogout} aria-label="Deconectare" title="Deconectare">
          <Icon name="logout" />
        </button>
      </div>
    </>
  )
}
