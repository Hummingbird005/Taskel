import { attachmentsApi } from '../api/attachments'
import DataTable from './ui/DataTable'
import EmptyState from './ui/EmptyState'
import { TableSkeleton, TaskListSkeleton } from './ui/Skeleton'
import { useEffect, useState } from 'react'
import type { User } from '../api/auth'
import { ApiError } from '../api/client'
import type { TaskItem } from '../api/tasks'
import { teamApi, type ProjectWorkload, type Team as TeamData, type TeamMember } from '../api/team'
import { countLabel, tasksLabel } from '../lib/text'
import { reassignError } from '../lib/reassign'
import { rescheduleError } from '../lib/reschedule'
import type { UserSummary } from '../api/users'
import { AwayMark } from './Away'
import Icon, { type IconName } from './Icon'
import TaskDetail from './TaskDetail'
import TaskRow from './TaskRow'
import TeamArchive from './TeamArchive'
import TeamCalendar from './TeamCalendar'
import TeamProjects from './TeamProjects'
import TeamReassign from './TeamReassign'

export type TeamTab = 'load' | 'calendar' | 'projects' | 'archive' | 'reassign'

interface Props {
  user: User
  today: string
  onSessionExpired: () => void
  /** The tab to open with: "De realocat" from the link in the email about a colleague's move. */
  initialTab?: TeamTab
  /** Opens a project's list of tasks. */
  onOpenProject?: (project: { id: string; name: string }) => void
}

type MemberTasks = { status: 'loading' } | { status: 'error' } | { status: 'ready'; tasks: TaskItem[] }

const ROLE_LABEL = { user: '', manager: 'Manager', admin: 'Administrator' } as const

/** The manager's screen: how loaded each person in the department is, and what they are working on. */
/** Why there is no team to show yet, and what to do about it. */
function noTeamText(isAdmin: boolean, hasDepartments: boolean): string {
  if (!isAdmin) return 'Nu ai un departament setat, așa că nu există o echipă de afișat. Cere unui administrator să îl seteze.'
  return hasDepartments
    ? 'Alege un departament ca să îi vezi încărcarea.'
    : 'Niciun utilizator nu are încă un departament. Setează departamentele din „Utilizatori”.'
}

export default function Team({ user, today, onSessionExpired, initialTab = 'load', onOpenProject }: Props) {
  const [team, setTeam] = useState<TeamData | null>(null)
  const [department, setDepartment] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [openMember, setOpenMember] = useState<string | null>(null)
  const [memberTasks, setMemberTasks] = useState<MemberTasks>({ status: 'loading' })
  const [tab, setTab] = useState<TeamTab>(initialTab)
  // The department's projects, for the "Proiecte" tab and the project filter of the other two.
  const [projects, setProjects] = useState<ProjectWorkload[] | null>(null)
  const [projectsFailed, setProjectsFailed] = useState(false)
  const [projectId, setProjectId] = useState<string | null>(null)
  // An administrator's list of the tasks left by people who had no department.
  const [showUnplaced, setShowUnplaced] = useState(false)
  // Raised when a task changed hands, to count everyone's again.
  const [version, setVersion] = useState(0)

  useEffect(() => {
    let cancelled = false
    teamApi
      .get(today, department, projectId)
      .then((loaded) => {
        if (cancelled) return
        setTeam(loaded)
        setError(null)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else if (err instanceof ApiError && err.status === 403) setError('Nu ai acces la statisticile echipei.')
        else setError('Nu am putut încărca statisticile echipei.')
      })
    return () => {
      cancelled = true
    }
  }, [today, department, projectId, version, onSessionExpired])

  useEffect(() => {
    let cancelled = false
    teamApi
      .projects(today, department)
      .then((loaded) => !cancelled && (setProjects(loaded.projects), setProjectsFailed(false)))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setProjectsFailed(true)
      })
    return () => {
      cancelled = true
    }
  }, [today, department, onSessionExpired])

  function toggleMember(member: TeamMember) {
    if (openMember === member.user.id) {
      setOpenMember(null)
      return
    }
    setOpenMember(member.user.id)
    setMemberTasks({ status: 'loading' })
    teamApi
      .memberTasks(member.user.id, team?.department)
      .then((tasks) => setMemberTasks({ status: 'ready', tasks }))
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setMemberTasks({ status: 'error' })
      })
  }

  if (error) {
    return (
      <EmptyState error title="Echipa nu a putut fi încărcată">
        {error}
      </EmptyState>
    )
  }
  if (!team) return <TableSkeleton />

  const canChooseDepartment = user.role === 'admin' && team.departments.length > 0
  const departmentPicker = canChooseDepartment && (
    <label className="team-department">
      <span>Departament</span>
      <select
        value={team.department ?? ''}
        onChange={(e) => {
          setOpenMember(null)
          setProjectId(null)
          setDepartment(e.target.value || null)
        }}
        aria-label="Departament"
      >
        {!team.department && <option value="">Alege un departament</option>}
        {team.departments.map((name) => (
          <option key={name} value={name}>
            {name}
          </option>
        ))}
      </select>
    </label>
  )

  const unplaced = team.toReassignWithoutDepartment > 0 && (
    <div className="reassign-unplaced">
      <div className="reassign-notice" role="status">
        <Icon name="forward" />
        <span>
          {team.toReassignWithoutDepartment === 1
            ? 'Un task al cuiva fără departament, mutat sau plecat, așteaptă să-l dai cuiva.'
            : `${tasksLabel(team.toReassignWithoutDepartment)} ale unor oameni fără departament, mutați sau plecați, așteaptă să le dai cuiva.`}
        </span>
        <button type="button" className="link" onClick={() => setShowUnplaced((v) => !v)} aria-expanded={showUnplaced}>
          {showUnplaced ? 'Ascunde lista' : 'Vezi lista'}
        </button>
      </div>
      {showUnplaced && (
        <TeamReassign
          department={null}
          members={[]}
          anyone
          today={today}
          onSessionExpired={onSessionExpired}
          onCountChanged={(count) => setTeam((prev) => (prev ? { ...prev, toReassignWithoutDepartment: count } : prev))}
        />
      )}
    </div>
  )

  if (!team.department) {
    return (
      <div className="team">
        {departmentPicker}
        {unplaced}
        <EmptyState icon="users" title="Nicio echipă de afișat">
          {noTeamText(user.role === 'admin', team.departments.length > 0)}
        </EmptyState>
      </div>
    )
  }

  const { totals, members } = team
  const atRisk = projects?.filter((p) => p.risk === 'high').length ?? 0
  const filtered = projects?.find((p) => p.id === projectId)
  const projectFilter = projects && projects.length > 0 && (
    <div className="team-project-filter">
      <label className="team-department">
        <span>Proiect</span>
        <select
          value={projectId ?? ''}
          onChange={(e) => {
            setOpenMember(null)
            setProjectId(e.target.value || null)
          }}
          aria-label="Proiect"
        >
          <option value="">Toate task-urile</option>
          {projects.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name}
            </option>
          ))}
        </select>
      </label>
      {filtered && <span className="muted">Doar task-urile proiectului „{filtered.name}”, ale oamenilor din {team.department}.</span>}
    </div>
  )
  const maxOpen = Math.max(1, ...members.map((m) => m.stats.open))

  const tile = (label: string, value: number, icon: IconName, tone?: 'danger') => (
    <div className={tone ? `stat static ${tone}` : 'stat static'}>
      <span className="stat-label">
        <Icon name={icon} size={15} />
        {label}
      </span>
      <span className="stat-value">{value}</span>
    </div>
  )

  return (
    <div className="team">
      <div className="team-head">
        <div>
          <h2>{team.department}</h2>
          <p className="muted">
            {countLabel(members.length, 'persoană', 'persoane')} · {tasksLabel(totals.open)}{' '}
            {totals.open === 1 ? 'deschis' : 'deschise'}
          </p>
        </div>
        {departmentPicker}
      </div>

      {unplaced}

      <div className="tabs" role="tablist" aria-label="Vederea echipei">
        <button type="button" role="tab" aria-selected={tab === 'load'} onClick={() => setTab('load')}>
          <Icon name="users" />
          Încărcare
        </button>
        <button type="button" role="tab" aria-selected={tab === 'calendar'} onClick={() => setTab('calendar')}>
          <Icon name="calendar" />
          Calendar
        </button>
        <button type="button" role="tab" aria-selected={tab === 'projects'} onClick={() => setTab('projects')}>
          <Icon name="folder" />
          Proiecte
          {atRisk > 0 && (
            <span className="tab-count danger" aria-label={`, ${atRisk === 1 ? 'un proiect' : `${atRisk} proiecte`} în risc`}>
              {atRisk}
            </span>
          )}
        </button>
        <button type="button" role="tab" aria-selected={tab === 'archive'} onClick={() => setTab('archive')}>
          <Icon name="checkCircle" />
          Arhivă
        </button>
        {(team.toReassign > 0 || tab === 'reassign') && (
          <button type="button" role="tab" aria-selected={tab === 'reassign'} onClick={() => setTab('reassign')}>
            <Icon name="forward" />
            De realocat
            {team.toReassign > 0 && (
              <span className="tab-count" aria-label={`, ${tasksLabel(team.toReassign)}`}>
                {team.toReassign}
              </span>
            )}
          </button>
        )}
      </div>

      {(tab === 'load' || tab === 'calendar') && projectFilter}

      {tab === 'projects' ? (
        <TeamProjects
          projects={projects}
          failed={projectsFailed}
          today={today}
          onShowLoad={(id) => {
            setOpenMember(null)
            setProjectId(id)
            setTab('load')
          }}
          onOpenProject={onOpenProject}
        />
      ) : tab === 'calendar' ? (
        <TeamCalendar department={team.department} projectId={projectId} today={today} onSessionExpired={onSessionExpired} />
      ) : tab === 'reassign' ? (
        <TeamReassign
          key={team.department}
          department={team.department}
          members={members}
          anyone={user.role === 'admin'}
          today={today}
          onSessionExpired={onSessionExpired}
          onCountChanged={(count) => setTeam((prev) => (prev ? { ...prev, toReassign: count } : prev))}
        />
      ) : tab === 'archive' ? (
        <TeamArchive key={team.department} department={team.department} today={today} onSessionExpired={onSessionExpired} />
      ) : (
        <>
          {team.toReassign > 0 && (
            <div className="reassign-notice" role="status">
              <Icon name="forward" />
              <span>
                {team.toReassign === 1
                  ? 'Un task al unui coleg mutat sau plecat așteaptă să-l dai cuiva.'
                  : `${tasksLabel(team.toReassign)} ale colegilor mutați sau plecați așteaptă să le dai cuiva.`}
              </span>
              <button type="button" className="link" onClick={() => setTab('reassign')}>
                Vezi lista
              </button>
            </div>
          )}
          <div className="stats">
            {tile('Deschise', totals.open, 'inbox')}
            {tile('Întârziate', totals.overdue, 'alert', totals.overdue > 0 ? 'danger' : undefined)}
            {tile('Cu termen azi', totals.dueToday, 'sun')}
            {tile('Rezolvate, 7 zile', totals.completedLast7Days, 'checkCircle')}
            {tile('Rezolvate, 30 de zile', totals.completedLast30Days, 'checkCircle')}
          </div>

          <DataTable label="Încărcarea pe persoane">
              <thead>
                <tr>
                  <th scope="col">Persoană</th>
                  <th scope="col" className="load-col">
                    Deschise
                  </th>
                  <th scope="col" className="num">
                    Întârziate
                  </th>
                  <th scope="col" className="num">
                    Azi
                  </th>
                  <th scope="col" className="num">
                    Următoarele 7 zile
                  </th>
                  <th scope="col" className="num">
                    Prioritate ridicată
                  </th>
                  <th scope="col" className="num">
                    Rezolvate, 7 zile
                  </th>
                  <th scope="col" className="num">
                    Rezolvate, 30 de zile
                  </th>
                </tr>
              </thead>
              <tbody>
                {members.map((member) => {
                  const { stats } = member
                  const isOpen = openMember === member.user.id
                  return [
                    <tr key={member.user.id} className={isOpen ? 'open' : ''}>
                      <th scope="row">
                        <button
                          type="button"
                          className="member-toggle"
                          aria-expanded={isOpen}
                          onClick={() => toggleMember(member)}
                          title={`Vezi task-urile: ${member.user.displayName}`}
                        >
                          <Icon name={isOpen ? 'chevronDown' : 'chevronRight'} />
                          <span className="member-name">
                            {member.user.displayName}
                            <AwayMark user={member.user} />
                            {ROLE_LABEL[member.role] && <small className="muted">{ROLE_LABEL[member.role]}</small>}
                          </span>
                        </button>
                      </th>
                      <td className="load-col" data-label="Deschise">
                        <span className="load">
                          <span className="meter-track" aria-hidden="true">
                            <span className="meter-bar" style={{ width: `${(stats.open / maxOpen) * 100}%` }} />
                          </span>
                          <span className="meter-figure">{stats.open}</span>
                        </span>
                      </td>
                      <td className="num" data-label="Întârziate">
                        {stats.overdue > 0 ? (
                          <span className="chip overdue">
                            <Icon name="alert" size={13} />
                            {stats.overdue}
                            <span className="visually-hidden">{stats.overdue === 1 ? ' întârziat' : ' întârziate'}</span>
                          </span>
                        ) : (
                          0
                        )}
                      </td>
                      <td className="num" data-label="Azi">{stats.dueToday}</td>
                      <td className="num" data-label="Următoarele 7 zile">{stats.dueNext7Days}</td>
                      <td className="num" data-label="Prioritate ridicată">{stats.highPriorityOpen}</td>
                      <td className="num" data-label="Rezolvate, 7 zile">{stats.completedLast7Days}</td>
                      <td className="num" data-label="Rezolvate, 30 de zile">{stats.completedLast30Days}</td>
                    </tr>,
                    isOpen && (
                      <tr key={`${member.user.id}-tasks`} className="member-tasks">
                        <td colSpan={8}>
                          <MemberTaskList
                        state={memberTasks}
                        today={today}
                        name={member.user.displayName}
                        memberId={member.user.id}
                        people={team.members.map((m) => m.user)}
                        onTaskGiven={(id) => {
                          setMemberTasks((prev) =>
                            prev.status === 'ready' ? { ...prev, tasks: prev.tasks.filter((t) => t.id !== id) } : prev,
                          )
                          setVersion((v) => v + 1)
                        }}
                        onTaskChanged={(updated) =>
                          setMemberTasks((prev) =>
                            prev.status === 'ready'
                              ? { ...prev, tasks: prev.tasks.map((t) => (t.id === updated.id ? updated : t)) }
                              : prev,
                          )
                        }
                      />
                        </td>
                      </tr>
                    ),
                  ]
                })}
              </tbody>
          </DataTable>
          <p className="muted team-note">
            Fiecărei persoane i se numără task-urile de care răspunde: cele alocate ei și cele proprii, nealocate altcuiva.
            Deschide unul ca să-l citești, să-l muți sau să-l dai altcuiva. Task-urile finalizate de mai mult de 30 de zile sunt în „Arhivă”, chiar dacă cine le-a
            rezolvat s-a mutat între timp în alt departament.
          </p>
        </>
      )}
    </div>
  )
}

function MemberTaskList({
  state,
  today,
  name,
  memberId,
  people,
  onTaskChanged,
  onTaskGiven,
}: {
  state: MemberTasks
  today: string
  name: string
  memberId: string
  /** A task whose due date the manager moved, to update the list. */
  onTaskChanged: (task: TaskItem) => void
  /** The department's people, to give a task to. */
  people: UserSummary[]
  /** A task the manager gave to someone else, to leave the list. */
  onTaskGiven: (id: string) => void
}) {
  // The task opened from the list, read only.
  const [openTask, setOpenTask] = useState<TaskItem | null>(null)

  if (state.status === 'loading') {
    return (
      <div className="member-task-lists">
        <TaskListSkeleton rows={3} />
      </div>
    )
  }
  if (state.status === 'error') {
    return (
      <div className="member-task-lists">
        <p className="error" role="alert">
          Nu am putut încărca task-urile.
        </p>
      </div>
    )
  }

  const open = state.tasks.filter((t) => !t.isCompleted)
  const completed = state.tasks
    .filter((t) => t.isCompleted)
    .sort((a, b) => (b.completedAt ?? '').localeCompare(a.completedAt ?? ''))
    .slice(0, 10)
  if (state.tasks.length === 0) {
    return (
      <EmptyState compact icon="inbox" title="Niciun task">
        {name} nu are niciun task.
      </EmptyState>
    )
  }

  const row = (task: TaskItem) => <TaskRow key={task.id} task={task} today={today} onOpen={() => setOpenTask(task)} showHolder />

  return (
    <div className="member-task-lists">
      <h3>Deschise ({open.length})</h3>
      {open.length === 0 ? <p className="muted">Niciun task deschis.</p> : <ul className="task-list">{open.map(row)}</ul>}
      {completed.length > 0 && (
        <>
          <h3>Ultimele finalizate</h3>
          <ul className="task-list">{completed.map(row)}</ul>
        </>
      )}
      {openTask && (
        <TaskDetail
          task={openTask}
          today={today}
          attachmentUrl={(file) => attachmentsApi.memberDownloadUrl(memberId, openTask.id, file.id)}
          onReschedule={async (change) => {
            try {
              const updated = await teamApi.reschedule(openTask.id, change)
              setOpenTask(updated)
              onTaskChanged(updated)
              return null
            } catch (err) {
              return rescheduleError(err)
            }
          }}
          reassign={{
            people,
            onSubmit: async (given, to, note) => {
              try {
                await teamApi.reassignHeld(given.map((t) => t.id), to.id, note)
                setOpenTask(null)
                onTaskGiven(openTask.id)
                return null
              } catch (err) {
                return reassignError(err, given, to.displayName)
              }
            },
          }}
          onClose={() => setOpenTask(null)}
        />
      )}
    </div>
  )
}
