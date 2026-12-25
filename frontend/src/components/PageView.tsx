import type { User } from '../api/auth'
import type { View } from '../lib/taskViews'
import AdminUsers from './AdminUsers'
import AuditLog from './AuditLog'
import EmailNotifications from './EmailNotifications'
import Groups from './Groups'
import AbsencePanel from './AbsencePanel'
import Integrations from './Integrations'
import Projects from './Projects'
import SystemSettings from './SystemSettings'
import Team, { type TeamTab } from './Team'
import TeamTasks from './TeamTasks'

interface Props {
  kind: View['kind']
  user: User
  today: string
  onSessionExpired: () => void
  /** The signed-in account itself was changed (its role or department). */
  onUserChanged: () => void
  onGroupsChanged: () => void
  /** A project was created, changed, closed or deleted: the sidebar lists them. */
  onProjectsChanged?: () => void
  /** Opens a project's list of tasks. */
  onOpenProject?: (project: { id: string; name: string }) => void
  onAttachmentLimitChanged: () => void
  /** Opens one of the user's tasks over the page. */
  onOpenTask: (id: string) => void
  /** The user's tasks changed on the server. */
  onTasksChanged: () => void
  /** The team page's tab to open with, from a link in an email. */
  teamTab?: TeamTab
}

/** The views that are pages of their own rather than lists of tasks. */
export default function PageView({
  kind,
  user,
  today,
  onSessionExpired,
  onUserChanged,
  onGroupsChanged,
  onProjectsChanged,
  onOpenProject,
  onAttachmentLimitChanged,
  onOpenTask,
  onTasksChanged,
  teamTab,
}: Props) {
  switch (kind) {
    case 'integrations':
      return (
        <>
          <EmailNotifications onSessionExpired={onSessionExpired} />
          <Integrations onSessionExpired={onSessionExpired} />
        </>
      )
    case 'absence':
      return (
        <AbsencePanel
          userId={user.id}
          today={today}
          onSessionExpired={onSessionExpired}
          onOpenTask={onOpenTask}
          onHandedOver={onTasksChanged}
        />
      )
    case 'team':
      return <Team user={user} today={today} onSessionExpired={onSessionExpired} initialTab={teamTab} onOpenProject={onOpenProject} />
    case 'teamTasks':
      return <TeamTasks user={user} today={today} onSessionExpired={onSessionExpired} />
    case 'groups':
      return <Groups user={user} onSessionExpired={onSessionExpired} onChanged={onGroupsChanged} />
    case 'projects':
      return (
        <Projects user={user} onSessionExpired={onSessionExpired} onChanged={onProjectsChanged} onOpenTasks={onOpenProject} />
      )
    case 'admin':
      return <AdminUsers user={user} onSessionExpired={onSessionExpired} onOwnAccountChanged={onUserChanged} />
    case 'settings':
      return <SystemSettings onSessionExpired={onSessionExpired} onAttachmentLimitChanged={onAttachmentLimitChanged} />
    case 'audit':
      return <AuditLog today={today} onSessionExpired={onSessionExpired} />
    default:
      return null
  }
}
