import type { User } from '../api/auth'
import type { View } from '../lib/taskViews'
import EmailNotifications from './EmailNotifications'
import Groups from './Groups'
import AbsencePanel from './AbsencePanel'
import Integrations from './Integrations'
import Projects from './Projects'
import Team, { type TeamTab } from './Team'
import TeamTasks from './TeamTasks'

interface Props {
  kind: View['kind']
  user: User
  today: string
  onSessionExpired: () => void
  onGroupsChanged: () => void
  /** A project was created, changed, closed or deleted: the sidebar lists them. */
  onProjectsChanged?: () => void
  /** Opens a project's list of tasks. */
  onOpenProject?: (project: { id: string; name: string }) => void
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
  onGroupsChanged,
  onProjectsChanged,
  onOpenProject,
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
    default:
      return null
  }
}
