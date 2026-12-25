import { useEffect, useMemo, useState, useSyncExternalStore, type ReactNode } from 'react'
import type { User } from '../api/auth'
import { ApiError } from '../api/client'
import { DEFAULT_DASHBOARD_SETTINGS, dashboardApi, type DashboardSettings } from '../api/dashboard'
import { attachmentsApi, DEFAULT_ATTACHMENT_LIMITS, type AttachmentLimits } from '../api/attachments'
import { groupsApi, type GroupListItem } from '../api/groups'
import { projectsApi, type ProjectListItem } from '../api/projects'
import { tasksApi, type TaskDraft, type TaskItem } from '../api/tasks'
import { addTask, claimTask, taskActions, type TaskActionContext } from '../lib/taskActions'
import { rememberPeople } from '../lib/people'
import { todayIso } from '../lib/dates'
import { isUnread, loadViewMode, saveViewMode, type TaskViewMode } from '../lib/inbox'
import { tasksLabel } from '../lib/text'
import {
  emptyMessage,
  emptyTitle,
  groupTasks,
  isDelegated,
  isMine,
  isOverdue,
  matchesSearch,
  PAGE_VIEWS,
  projectCounts,
  sourceOf,
  tagCounts,
  tasksInView,
  viewHint,
  viewTitle,
  type SortBy,
  type View,
} from '../lib/taskViews'
import Dashboard from './Dashboard'
import InboxView from './InboxView'
import EmailWarning from './EmailWarning'
import BackupWarning from './BackupWarning'
import AbsenceNotice from './AbsenceNotice'
import TokenWarning from './TokenWarning'
import NewTaskDialog from './NewTaskDialog'
import DueAlert from './DueAlert'
import Icon from './Icon'
import Banner from './ui/Banner'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { CardsSkeleton, TaskListSkeleton } from './ui/Skeleton'
import PageView from './PageView'
import Sidebar from './Sidebar'
import ThemeToggle from './ThemeToggle'
import TaskDetail from './TaskDetail'
import TaskRow from './TaskRow'
import ProjectBoard, { type ProjectBoardGrouping } from './ProjectBoard'
import { forgetProject, useProject } from '../lib/projectPeople'

interface Props {
  user: User
  /** Called when the signed-in account itself was changed (its role or department). */
  onUserChanged: () => void
  onLogout: () => void
  onSessionExpired: () => void
}

/**
 * The task named in the address (`?task=<id>`), as the links in Taskel's emails give it. Read once: the address is
 * cleaned at once, so reloading the page does not open it again.
 */
function taskFromLink(): string | null {
  const params = new URLSearchParams(window.location.search)
  const id = params.get('task')
  if (!id) return null
  params.delete('task')
  const rest = params.toString()
  window.history.replaceState(null, '', `${window.location.pathname}${rest ? `?${rest}` : ''}${window.location.hash}`)
  return /^[0-9a-f-]{36}$/i.test(id) ? id : null
}

/**
 * The page named in the address: the team's "De realocat" list (`?view=reassign`), as the email about a colleague's
 * move gives it, Integrări (`?view=integrations`), as the one about a token that expires, or
 * Concediu (`?view=absence`), as the one to a substitute. Read once, like `?task=`.
 */
function pageFromLink(): 'reassign' | 'integrations' | 'settings' | 'absence' | null {
  const params = new URLSearchParams(window.location.search)
  const page = params.get('view')
  if (page !== 'reassign' && page !== 'integrations' && page !== 'settings' && page !== 'absence') return null
  params.delete('view')
  const rest = params.toString()
  window.history.replaceState(null, '', `${window.location.pathname}${rest ? `?${rest}` : ''}${window.location.hash}`)
  return page
}

/**
 * The project named in the address (`?project=<id>`), as the project emails give it. Read once, like `?task=`.
 */
function projectFromLink(): string | null {
  const params = new URLSearchParams(window.location.search)
  const id = params.get('project')
  if (!id) return null
  params.delete('project')
  const rest = params.toString()
  window.history.replaceState(null, '', `${window.location.pathname}${rest ? `?${rest}` : ''}${window.location.hash}`)
  return /^[0-9a-f-]{36}$/i.test(id) ? id : null
}

/**
 * Completed tasks older than the list's, loaded on demand at the end of Finalizate, a page at a time. `query` is the
 * search they were loaded for; `next` is where the next page starts, null when there is none.
 */
interface Archive {
  query: string
  tasks: TaskItem[]
  next: string | null
  loaded: boolean
  loading: boolean
}

const EMPTY_ARCHIVE: Archive = { query: '', tasks: [], next: null, loaded: false, loading: false }

/** Wide enough to read a task beside the inbox's list; below it the task opens over the list. */
const PANE_QUERY = '(min-width: 1101px)'

function usePaneFits(): boolean {
  return useSyncExternalStore(
    (changed) => {
      const query = window.matchMedia(PANE_QUERY)
      query.addEventListener('change', changed)
      return () => query.removeEventListener('change', changed)
    },
    () => window.matchMedia(PANE_QUERY).matches,
  )
}

/** The signed-in app: sidebar with views, the dashboard or task list for the selected view, and the composer. */
export default function Workspace({ user, onUserChanged, onLogout, onSessionExpired }: Props) {
  const [tasks, setTasks] = useState<TaskItem[]>([])
  const [archive, setArchive] = useState<Archive>(EMPTY_ARCHIVE)
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(true)
  const [pageLinked] = useState(pageFromLink)
  const reassignLinked = pageLinked === 'reassign'
  const [closedAbsence, setClosedAbsence] = useState<string | null>(null)
  const [closedTokenWarning, setClosedTokenWarning] = useState<string | null>(null)
  const [view, setView] = useState<View>(() => {
    if (reassignLinked && user.role !== 'user') return { kind: 'team' }
    if (pageLinked === 'integrations' || pageLinked === 'absence') return { kind: pageLinked }
    if (pageLinked === 'settings' && user.role === 'admin') return { kind: 'settings' }
    const project = projectFromLink()
    // Named once the project is read, below.
    return project ? { kind: 'project', id: project, name: '' } : { kind: 'dashboard' }
  })
  const [sortBy, setSortBy] = useState<SortBy>('dueDate')
  const [search, setSearch] = useState('')
  // The task opened in its dialog. Looked up in `tasks` on each render, so the dialog shows every change.
  const [openId, setOpenId] = useState<string | null>(null)
  // When the open task was last read before this opening: the thread marks what is new since then.
  const [newSince, setNewSince] = useState<string | null>(null)
  const [viewMode, setViewMode] = useState<TaskViewMode>(loadViewMode)
  const paneFits = usePaneFits()
  const [adding, setAdding] = useState(false)
  const [groups, setGroups] = useState<GroupListItem[]>([])
  // The active projects the user may see; those they are in are offered for new tasks and listed in the sidebar.
  const [projects, setProjects] = useState<ProjectListItem[]>([])
  // The open project's tasks, as the server lists them: the user's own and those of the project's other people.
  const [projectTasks, setProjectTasks] = useState<{ id: string; tasks: TaskItem[] }>({ id: '', tasks: [] })
  const [attachmentLimits, setAttachmentLimits] = useState<AttachmentLimits>(DEFAULT_ATTACHMENT_LIMITS)
  const [sidebarOpen, setSidebarOpen] = useState(false)
  const [settings, setSettings] = useState<DashboardSettings>(DEFAULT_DASHBOARD_SETTINGS)
  const [customizing, setCustomizing] = useState(false)
  const [alertOpen, setAlertOpen] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  const today = todayIso()

  /** Shows the failure, or returns to the sign-in screen when the session is gone. */
  function handleFailure(err: unknown, fallback: string) {
    if (err instanceof ApiError && err.status === 401) onSessionExpired()
    else setError(fallback)
  }

  /** Reloads tasks and groups after something changed that this page cannot work out by itself. */
  async function refresh() {
    try {
      const [loaded, loadedGroups] = await Promise.all([tasksApi.list(), groupsApi.list().catch(() => groups)])
      setTasks(loaded)
      setGroups(loadedGroups)
      loadProjects()
    } catch (err) {
      handleFailure(err, 'Nu am putut reîncărca task-urile.')
    }
  }

  /** Reads the active projects again, after one was created, changed or closed. */
  function loadProjects() {
    projectsApi
      .list('active')
      .then(setProjects)
      .catch(() => {
        // Without them the sidebar lists no projects and new tasks are offered none; the rest works.
      })
  }

  useEffect(loadProjects, [user.id])

  // A project opened from an email link has no name yet: it is read, or the dashboard is shown when it cannot be.
  const unnamedProject = view.kind === 'project' && !view.name ? view.id : ''
  useEffect(() => {
    if (!unnamedProject) return
    let cancelled = false
    projectsApi
      .get(unnamedProject)
      .then((project) => {
        if (!cancelled) setView((v) => (v.kind === 'project' && v.id === project.id ? { ...v, name: project.name } : v))
      })
      .catch(() => {
        if (!cancelled) setView((v) => (v.kind === 'project' && v.id === unnamedProject ? { kind: 'dashboard' } : v))
      })
    return () => {
      cancelled = true
    }
  }, [unnamedProject])

  // A project's list asks the server for the tasks of the project's other people, each time it is opened.
  const openProjectId = view.kind === 'project' ? view.id : ''
  // A project's tasks as a list (the views' own modes) or as its Kanban board, by state or by milestone.
  const [projectLayout, setProjectLayout] = useState<'list' | 'board'>('list')
  const [boardGrouping, setBoardGrouping] = useState<ProjectBoardGrouping>('state')
  const openProject = useProject(openProjectId)
  useEffect(() => {
    if (!openProjectId) return
    let cancelled = false
    tasksApi
      .ofProject(openProjectId)
      .then((loaded) => {
        if (!cancelled) setProjectTasks({ id: openProjectId, tasks: loaded })
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca task-urile proiectului.')
      })
    return () => {
      cancelled = true
    }
  }, [openProjectId, onSessionExpired])

  useEffect(() => {
    let cancelled = false

    function reload() {
      tasksApi
        .list()
        .then((loaded) => {
          if (cancelled) return
          setTasks(loaded)
          setError(null)
        })
        .catch((err) => {
          if (cancelled) return
          if (err instanceof ApiError && err.status === 401) onSessionExpired()
          else setError('Nu am putut încărca task-urile. Verifică dacă serverul este pornit.')
        })
    }

    // First load: tasks and dashboard preferences together, so the reminder can be decided once.
    // Preferences that fail to load fall back to the defaults rather than blocking the app.
    Promise.all([
      tasksApi.list(),
      dashboardApi.get().catch(() => DEFAULT_DASHBOARD_SETTINGS),
      groupsApi.list().catch(() => [] as GroupListItem[]),
      attachmentsApi.limits().catch(() => DEFAULT_ATTACHMENT_LIMITS),
    ])
      .then(([loaded, loadedSettings, loadedGroups, loadedLimits]) => {
        if (cancelled) return
        setTasks(loaded)
        setSettings(loadedSettings)
        setGroups(loadedGroups)
        setAttachmentLimits(loadedLimits)
        const now = todayIso()
        // Only the user's own work calls for the reminder, not what they handed to others.
        const needsAttention = loaded.some(
          (t) => isMine(t) && !t.isCompleted && t.dueDate !== null && t.dueDate <= now,
        )
        // A link from an email ("Deschide în Taskel") opens its task, instead of the reminder.
        const linked = taskFromLink()
        if (linked) {
          if (loaded.some((t) => t.id === linked)) {
            setOpenId(linked)
            tasksApi.markRead(linked).catch(() => {})
          } else {
            // Completed long ago, it is not in the list but still opens.
            tasksApi
              .get(linked)
              .then((found) => {
                if (cancelled) return
                setTasks((current) => (current.some((t) => t.id === found.id) ? current : [...current, found]))
                setOpenId(found.id)
                tasksApi.markRead(found.id).catch(() => {})
              })
              .catch(() => {
                if (!cancelled) setNotice('Task-ul din link nu mai este în listele tale: a fost șters sau a trecut la altcineva.')
              })
          }
        }
        setAlertOpen(!linked && loadedSettings.showDueAlert && needsAttention)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca task-urile. Verifică dacă serverul este pornit.')
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })

    // Tasks can be added from outside this page (e.g. the Outlook macro),
    // so pick them up when the user comes back to it.
    window.addEventListener('focus', reload)
    return () => {
      cancelled = true
      window.removeEventListener('focus', reload)
    }
  }, [onSessionExpired, user.id])

  // The user's own work, and what they assigned to other people. Views, counts, the dashboard
  // and the reminder are about the first; the second has its own view.
  // The list and what was loaded from the archive; a task in both is the list's, which is kept up to date.
  const known = useMemo(() => {
    const listed = new Set(tasks.map((t) => t.id))
    return [...tasks, ...archive.tasks.filter((t) => !listed.has(t.id))]
  }, [tasks, archive.tasks])
  // People are searched, not all loaded: those on the tasks are kept so a picker can name the current assignee.
  useEffect(() => {
    rememberPeople(
      known.flatMap((t) => [
        t.assignee,
        ...(t.forwards ?? []).flatMap((f) => [f.from, f.toUser]),
        ...(t.distributions ?? []).map((d) => d.assignee),
      ]),
    )
  }, [known])
  const mine = useMemo(() => known.filter(isMine), [known])
  const delegated = useMemo(() => known.filter(isDelegated), [known])
  // Tasks waiting on the user's groups, and tasks they passed on and can still read.
  const claimable = useMemo(() => known.filter((t) => t.access === 'group'), [known])
  const forwarded = useMemo(() => known.filter((t) => t.access === 'viewer'), [known])
  // The open project's tasks: the user's own as kept up to date here, and the others' as the server listed them.
  const ofProject = useMemo(() => {
    if (!openProjectId) return []
    const own = known.filter((t) => t.project?.id === openProjectId)
    const ownIds = new Set(own.map((t) => t.id))
    const others = projectTasks.id === openProjectId ? projectTasks.tasks.filter((t) => !ownIds.has(t.id)) : []
    return [...own, ...others]
  }, [known, projectTasks, openProjectId])
  // The projects a task can be put in: the active ones the user is in.
  const projectChoices = useMemo(() => projects.filter((p) => p.isMember), [projects])
  const sidebarProjects = useMemo(() => projectCounts(projectChoices, mine), [projectChoices, mine])

  const counts = useMemo(() => {
    const open = mine.filter((t) => !t.isCompleted)
    return {
      all: open.length,
      today: open.filter((t) => t.dueDate === today).length,
      upcoming: open.filter((t) => t.dueDate !== null && t.dueDate > today).length,
      overdue: open.filter((t) => isOverdue(t, today)).length,
      delegated: delegated.filter((t) => !t.isCompleted).length,
      claimable: claimable.filter((t) => !t.isCompleted).length,
      forwarded: forwarded.filter((t) => !t.isCompleted).length,
    }
  }, [mine, delegated, claimable, forwarded, today])

  const tags = useMemo(() => tagCounts(mine), [mine])

  const sections = useMemo(() => {
    const source = sourceOf(view, { mine, delegated, claimable, forwarded, project: ofProject })
    const visible = tasksInView(source, view, today).filter((t) => matchesSearch(t, search))
    return groupTasks(visible, sortBy, today)
  }, [mine, delegated, claimable, forwarded, ofProject, view, today, search, sortBy])

  const visibleCount = sections.reduce((sum, group) => sum + group.tasks.length, 0)
  const visibleTasks = useMemo(() => sections.flatMap((group) => group.tasks), [sections])
  const unreadCount = visibleTasks.filter(isUnread).length

  /** Opens a task that may not be in the lists, as one completed long ago. */
  async function openFromServer(id: string) {
    try {
      const found = await tasksApi.get(id)
      setTasks((current) => [...current.filter((t) => t.id !== id), found])
      setOpenId(id)
      setNewSince(found.inbox?.unread ? found.inbox.readAt : null)
      tasksApi.markRead(id).catch(() => {})
    } catch (err) {
      handleFailure(err, 'Task-ul nu a putut fi deschis: poate a fost șters.')
    }
  }

  /** Opens a task and marks it read; the thread keeps a line where what is new since the last visit starts. */
  function openTask(id: string) {
    const task = known.find((t) => t.id === id) ?? ofProject.find((t) => t.id === id)
    // A task from the archive joins the list while it is worked on, so every action can update it.
    // Another person's project task is only read: it stays out of the user's own lists.
    if (task && archive.tasks.some((t) => t.id === id) && !tasks.some((t) => t.id === id)) setTasks((current) => [...current, task])
    setOpenId(id)
    setNewSince(task?.inbox?.unread ? task.inbox.readAt : null)
    if (!task) return
    if (task.inbox) {
      const readAt = new Date().toISOString()
      setTasks((prev) => prev.map((t) => (t.id === id && t.inbox ? { ...t, inbox: { ...t.inbox, unread: false, readAt } } : t)))
    }
    tasksApi.markRead(id).catch((err) => {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
    })
  }

  /** Marks a task unread, or read without opening it. */
  function toggleUnread(task: TaskItem) {
    const unread = !isUnread(task)
    setTasks((prev) =>
      prev.map((t) =>
        t.id === task.id
          ? {
              ...t,
              inbox: {
                lastActivityAt: t.createdAt,
                latest: null,
                ...t.inbox,
                unread,
                readAt: unread ? (t.inbox?.readAt ?? null) : new Date().toISOString(),
              },
            }
          : t,
      ),
    )
    ;(unread ? tasksApi.markUnread(task.id) : tasksApi.markRead(task.id)).catch((err) => {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError('Nu am putut schimba starea de citit a task-ului.')
    })
  }

  function changeViewMode(mode: TaskViewMode) {
    // The task read in the pane would otherwise jump into a dialog over the list.
    if (mode !== viewMode) setOpenId(null)
    setViewMode(mode)
    saveViewMode(mode)
  }

  function selectView(next: View) {
    setView(next)
    setSearch('')
    setOpenId(null)
    setSidebarOpen(false)
    setCustomizing(false)
    setAlertOpen(false)
    setNotice(null)
  }

  /** Applies a dashboard change right away and saves it; a failed save is undone. */
  async function changeSettings(next: DashboardSettings) {
    const previous = settings
    setSettings(next)
    try {
      await dashboardApi.save(next)
      setError(null)
    } catch (err) {
      setSettings(previous)
      handleFailure(err, 'Nu am putut salva dashboard-ul.')
    }
  }

  const actionContext: TaskActionContext = {
    setTasks,
    setNotice,
    setError,
    closeTask: () => setOpenId(null),
    refresh,
    onSessionExpired,
  }

  // New tasks start in the view they are added from: tagged in a tag view, due today in Today.
  const composerDefaults: TaskDraft = {
    title: '',
    startDate: null,
    priority: 'medium',
    dueDate: view.kind === 'today' ? today : null,
    tags: view.kind === 'tag' ? [view.tag] : [],
    projectId: view.kind === 'project' && projectChoices.some((p) => p.id === view.id) ? view.id : null,
  }
  const isDashboard = view.kind === 'dashboard'
  const showsTasks =
    !isDashboard && !PAGE_VIEWS.has(view.kind)
  // New tasks are written in a dialog, opened from the header of the dashboard and of every task list.
  const canAdd = !loading && (isDashboard || showsTasks)
  const newTaskButton = canAdd && (
    <Button variant="primary" onClick={() => setAdding(true)}>
      <Icon name="plus" />
      Task nou
    </Button>
  )
  const hint = viewHint(view)
  const boardMode = view.kind === 'project' && projectLayout === 'board'
  const inboxMode = showsTasks && !boardMode && viewMode === 'inbox'

  function renderTask(task: TaskItem) {
    return (
      <TaskRow
        key={task.id}
        task={task}
        today={today}
        onOpen={() => openTask(task.id)}
        onClaim={() =>
          claimTask(actionContext, task).then((failure) => {
            if (failure) setError(failure)
          })
        }
        showHolder={task.access === 'viewer'}
        showProject={view.kind !== 'project'}
      />
    )
  }

  const searching = search.trim().length > 0

  /** What an empty list offers: clearing the search, or adding a task. */
  function emptyAction() {
    if (searching) return <Button onClick={() => setSearch('')}>Șterge căutarea</Button>
    if (!canAdd) return undefined
    return (
      <Button variant="primary" onClick={() => setAdding(true)}>
        <Icon name="plus" />
        Adaugă un task
      </Button>
    )
  }

  /** The dashboard, or the selected list of tasks grouped in sections. */
  function renderTasks() {
    if (loading) return isDashboard ? <CardsSkeleton /> : <TaskListSkeleton />
    if (isDashboard) {
      return (
        <Dashboard
          tasks={mine}
          delegated={delegated}
          today={today}
          settings={settings}
          customizing={customizing}
          onChange={changeSettings}
          onDone={() => setCustomizing(false)}
          onOpen={selectView}
        />
      )
    }
    if (inboxMode) {
      return (
        <InboxView
          tasks={visibleTasks}
          today={today}
          currentUserId={user.id}
          currentUserName={user.displayName ?? user.email}
          selectedId={openId}
          onSelect={openTask}
          onToggleUnread={toggleUnread}
          renderDetail={paneFits ? (task, tools) => renderDetail(task, true, tools) : undefined}
          footer={renderArchive()}
          empty={
            <EmptyState {...emptyTitle(view, searching)} action={emptyAction()}>
              {emptyMessage(view, searching)}
            </EmptyState>
          }
        />
      )
    }
    if (boardMode && view.kind === 'project') {
      const milestones = openProject?.id === view.id ? (openProject.milestones ?? []) : []
      return (
        <>
          <div className="project-board-tools">
            <div className="segmented" role="group" aria-label="Coloanele tablei">
              <button type="button" aria-pressed={boardGrouping === 'state'} onClick={() => setBoardGrouping('state')}>
                Pe stare
              </button>
              <button
                type="button"
                aria-pressed={boardGrouping === 'milestone'}
                onClick={() => setBoardGrouping('milestone')}
                disabled={milestones.length === 0}
                title={milestones.length === 0 ? 'Proiectul nu are etape.' : undefined}
              >
                Pe etape
              </button>
            </div>
            {boardGrouping === 'milestone' && milestones.length > 0 && (
              <span className="muted">Trage task-urile create de tine dintr-o etapă în alta.</span>
            )}
          </div>
          <ProjectBoard
            tasks={visibleTasks}
            milestones={milestones}
            today={today}
            grouping={milestones.length === 0 ? 'state' : boardGrouping}
            onOpen={(task) => openTask(task.id)}
            onMoveToMilestone={async (task, milestoneId) => {
              try {
                const updated = await tasksApi.setProject(task.id, view.id, milestoneId)
                setTasks((prev) => prev.map((t) => (t.id === updated.id ? updated : t)))
                setProjectTasks((prev) => ({ ...prev, tasks: prev.tasks.map((t) => (t.id === updated.id ? updated : t)) }))
                forgetProject(view.id)
                return null
              } catch (err) {
                if (err instanceof ApiError && err.status === 401) onSessionExpired()
                return 'Task-ul nu a putut fi mutat în altă etapă.'
              }
            }}
          />
        </>
      )
    }
    if (visibleCount === 0) {
      return (
        <EmptyState {...emptyTitle(view, searching)} action={emptyAction()}>
          {emptyMessage(view, searching)}
        </EmptyState>
      )
    }
    return sections.map((group) => (
      <section key={group.key} className="task-group">
        {group.label && (
          <h2 className={['divider', group.tone].filter(Boolean).join(' ')}>
            <span>
              {group.label} <span className="divider-count">{group.tasks.length}</span>
            </span>
          </h2>
        )}
        <ul className="task-list">{group.tasks.map(renderTask)}</ul>
      </section>
    ))
  }

  /** Loads the next page of the archive, or its first page for a new search. */
  async function loadArchive() {
    const query = search.trim()
    const fresh = !archive.loaded || archive.query !== query
    setArchive((current) => ({ ...current, loading: true }))
    try {
      const page = await tasksApi.archive(fresh ? null : archive.next, query)
      setArchive((current) => {
        const kept = fresh ? [] : current.tasks
        const seen = new Set(kept.map((t) => t.id))
        // A page starts with the last task of the one before when both were completed at the same instant.
        return { query, tasks: [...kept, ...page.tasks.filter((t) => !seen.has(t.id))], next: page.next, loaded: true, loading: false }
      })
    } catch (err) {
      setArchive((current) => ({ ...current, loading: false }))
      handleFailure(err, 'Nu am putut încărca task-urile finalizate mai vechi.')
    }
  }

  /** The end of Finalizate: the button that reads the archive, or the note that nothing older is left. */
  function renderArchive() {
    if (loading || view.kind !== 'completed') return null
    const current = archive.loaded && archive.query === search.trim()
    if (current && archive.next === null) {
      return (
        <p className="archive-end">
          {searching ? 'Nu mai sunt task-uri finalizate care să se potrivească căutării.' : 'Nu mai sunt task-uri finalizate mai vechi.'}
        </p>
      )
    }
    let label = 'Arată task-urile finalizate mai vechi'
    if (current) label = 'Încarcă mai multe'
    else if (searching) label = 'Caută și în task-urile finalizate mai vechi'
    return (
      <div className="archive-more">
        <Button onClick={loadArchive} disabled={archive.loading}>
          {archive.loading ? 'Se încarcă…' : label}
        </Button>
      </div>
    )
  }

  /** The open task: in its dialog, or in the inbox's reading pane. */
  function renderDetail(task: TaskItem, inline: boolean, tools?: ReactNode) {
    return (
      <TaskDetail
        // A new dialog for another task, so nothing typed for one is left in the other.
        key={task.id}
        task={task}
        today={today}
        actions={task.access === 'viewer' ? undefined : taskActions(actionContext, task)}
        groups={groups}
        currentUser={user}
        attachmentLimits={attachmentLimits}
        onTagClick={(tag) => selectView({ kind: 'tag', tag })}
        projects={projectChoices}
        onProjectClick={(project) => selectView({ kind: 'project', id: project.id, name: project.name })}
        onSessionExpired={onSessionExpired}
        onClose={() => setOpenId(null)}
        inline={inline}
        newSince={newSince}
        extraTools={tools}
      />
    )
  }

  const opened = openId
    ? (tasks.find((t) => t.id === openId) ?? archive.tasks.find((t) => t.id === openId) ?? ofProject.find((t) => t.id === openId))
    : undefined
  const wide = isDashboard || (PAGE_VIEWS.has(view.kind) && view.kind !== 'integrations' && view.kind !== 'absence')

  return (
    <div className={sidebarOpen ? 'workspace sidebar-open' : 'workspace'}>
      <Sidebar
        user={user}
        view={view}
        counts={counts}
        tags={tags}
        projects={sidebarProjects}
        onSelect={selectView}
        onLogout={onLogout}
      />
      <button
        type="button"
        className="sidebar-backdrop"
        aria-label="Închide meniul"
        tabIndex={sidebarOpen ? 0 : -1}
        onClick={() => setSidebarOpen(false)}
      />

      <main className={['main', wide && 'wide', inboxMode && 'inbox-mode'].filter(Boolean).join(' ')}>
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
            <h1>
              {view.kind === 'tag' && <span className="title-hash">#</span>}
              {viewTitle(view)}
            </h1>
            {showsTasks && !loading && (
              <span className="main-subtitle">
                {tasksLabel(visibleCount)}
                {inboxMode && unreadCount > 0 && ` · ${unreadCount} ${unreadCount === 1 ? 'necitit' : 'necitite'}`}
              </span>
            )}
          </div>
          {isDashboard && !loading && (
            <div className="main-tools">
              {newTaskButton}
              <button
                type="button"
                className="button ghost"
                aria-pressed={customizing}
                onClick={() => setCustomizing((on) => !on)}
              >
                <Icon name="settings" />
                {customizing ? 'Gata' : 'Personalizează'}
              </button>
            </div>
          )}
          {showsTasks && (
            <div className="main-tools">
              <label className="search">
                <Icon name="search" />
                <input
                  type="search"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  placeholder="Caută task-uri"
                  aria-label="Caută task-uri"
                />
              </label>
              <div className="segmented view-mode" role="group" aria-label="Cum sunt arătate task-urile">
                <button
                  type="button"
                  aria-pressed={!boardMode && viewMode === 'list'}
                  onClick={() => (setProjectLayout('list'), changeViewMode('list'))}
                  title="Listă"
                >
                  <Icon name="list" />
                  <span className="view-mode-label">Listă</span>
                </button>
                <button
                  type="button"
                  aria-pressed={!boardMode && viewMode === 'inbox'}
                  onClick={() => (setProjectLayout('list'), changeViewMode('inbox'))}
                  title="Inbox, ca în email"
                >
                  <Icon name="inbox" />
                  <span className="view-mode-label">Inbox</span>
                </button>
                {view.kind === 'project' && (
                  <button
                    type="button"
                    aria-pressed={boardMode}
                    onClick={() => {
                      setOpenId(null)
                      setProjectLayout('board')
                    }}
                    title="Tabla proiectului"
                  >
                    <Icon name="board" />
                    <span className="view-mode-label">Kanban</span>
                  </button>
                )}
              </div>
              {!inboxMode && !boardMode && (
              <label className="sort">
                <span className="visually-hidden">Sortează task-urile</span>
                <select value={sortBy} onChange={(e) => setSortBy(e.target.value as SortBy)} aria-label="Sortează task-urile">
                  <option value="dueDate">După termen</option>
                  <option value="priority">După prioritate</option>
                  <option value="created">După data creării</option>
                </select>
              </label>
              )}
              {newTaskButton}
            </div>
          )}
          <ThemeToggle className="header-theme-toggle" />
        </header>

        <div className="main-scroll">
          {notice && (
            <Banner tone="info" onClose={() => setNotice(null)}>
              {notice}
            </Banner>
          )}
          {user.role === 'admin' && view.kind !== 'settings' && (
            <>
              <EmailWarning onOpenSettings={() => selectView({ kind: 'settings' })} />
              <BackupWarning onOpenSettings={() => selectView({ kind: 'settings' })} />
            </>
          )}
          {view.kind !== 'absence' && (
            <AbsenceNotice closed={closedAbsence} onClose={setClosedAbsence} onOpen={() => selectView({ kind: 'absence' })} />
          )}
          {view.kind !== 'integrations' && (
            <TokenWarning
              closed={closedTokenWarning}
              onClose={setClosedTokenWarning}
              onOpen={() => selectView({ kind: 'integrations' })}
            />
          )}
          {error && <Banner onClose={() => setError(null)}>{error}</Banner>}
          {hint && !loading && <p className="view-hint muted">{hint}</p>}
          {view.kind === 'project' && !loading && (
            <p className="project-export">
              <Icon name="download" size={15} />
              <span>Raportul proiectului:</span>
              <a href={projectsApi.exportUrl(view.id, 'xlsx')} download>
                Excel
              </a>
              <a href={projectsApi.exportUrl(view.id, 'csv')} download>
                CSV
              </a>
            </p>
          )}

          {PAGE_VIEWS.has(view.kind) ? (
            <PageView
              kind={view.kind}
              user={user}
              today={today}
              onSessionExpired={onSessionExpired}
              onUserChanged={onUserChanged}
              onGroupsChanged={() => {
                refresh()
              }}
              onProjectsChanged={loadProjects}
              onOpenProject={(project) => selectView({ kind: 'project', id: project.id, name: project.name })}
              onAttachmentLimitChanged={() => {
                attachmentsApi.limits().then(setAttachmentLimits).catch(() => {})
              }}
              onOpenTask={openFromServer}
              onTasksChanged={() => void refresh()}
              teamTab={reassignLinked ? 'reassign' : undefined}
            />
          ) : (
            <>
              {renderTasks()}
              {!inboxMode && renderArchive()}
            </>
          )}
        </div>

      </main>

      {opened && !(inboxMode && paneFits) && renderDetail(opened, false)}

      {adding && (
        <NewTaskDialog
          initial={composerDefaults}
          groups={groups}
          projects={projectChoices}
          currentUser={user}
          attachmentLimits={attachmentLimits}
          onSubmit={(draft, files) => addTask(actionContext, draft, files, attachmentLimits)}
          onClose={() => setAdding(false)}
        />
      )}

      {alertOpen && (
        <DueAlert
          overdue={mine.filter((t) => isOverdue(t, today)).sort((a, b) => (a.dueDate ?? '').localeCompare(b.dueDate ?? ''))}
          dueToday={mine.filter((t) => !t.isCompleted && t.dueDate === today)}
          onOpen={selectView}
          onClose={() => setAlertOpen(false)}
        />
      )}
    </div>
  )
}
