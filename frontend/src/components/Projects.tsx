import { useEffect, useState, type FormEvent } from 'react'
import type { User } from '../api/auth'
import { ApiError } from '../api/client'
import { groupsApi, type GroupListItem, type GroupSummary } from '../api/groups'
import { projectsApi, type MilestoneProgress, type ProjectDetail, type ProjectFilter, type ProjectListItem, type SaveProject } from '../api/projects'
import type { UserSummary } from '../api/users'
import { formatDueDate, formatRange, formatTimestamp } from '../lib/dates'
import { knownPerson, rememberPeople } from '../lib/people'
import { forgetProject } from '../lib/projectPeople'
import { GROUP_PREFIX } from '../lib/taskViews'
import { countLabel, tasksLabel } from '../lib/text'
import Icon from './Icon'
import ProjectFiles from './ProjectFiles'
import TargetPicker from './TargetPicker'
import Banner from './ui/Banner'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { TaskListSkeleton } from './ui/Skeleton'

interface Props {
  user: User
  onSessionExpired: () => void
  /** A project was created, changed, closed or deleted. */
  onChanged?: () => void
  /** Opens the project's list of tasks. */
  onOpenTasks?: (project: { id: string; name: string }) => void
}

/** What the page shows: the list, a project, or the form for a new or existing one. */
type Screen = { kind: 'list' } | { kind: 'project'; id: string; notice?: string } | { kind: 'form'; project: ProjectDetail | null }

const FILTERS: { value: ProjectFilter; label: string }[] = [
  { value: 'active', label: 'Active' },
  { value: 'closed', label: 'Încheiate' },
  { value: 'all', label: 'Toate' },
]

/** After a save that took people out of the project: where the tasks they held went. */
function leftBehind(count: number): string | undefined {
  if (!count) return undefined
  return `${count === 1 ? 'Un task deschis al celor scoși din proiect a ajuns' : `${countLabel(count, 'task deschis', 'task-uri deschise')} ale celor scoși din proiect au ajuns`} la „De realocat”, pentru managerul lor.`
}

/** "10 ian. – 31 mar. 2027", "din 10 ian.", "până la 31 mar.", or nothing. */
function period(start: string | null, end: string | null): string | null {
  if (start && end) return formatRange(start, end)
  if (start) return `din ${formatDueDate(start)}`
  if (end) return `până la ${formatDueDate(end)}`
  return null
}

/**
 * Projects: larger pieces of work with their own people and groups. Everyone sees the projects they are in, managers
 * also those with people of their department, administrators all. People with the Proiecte role create them.
 */
export default function Projects({ user, onSessionExpired, onChanged, onOpenTasks }: Props) {
  const [screen, setScreen] = useState<Screen>({ kind: 'list' })
  const [filter, setFilter] = useState<ProjectFilter>('active')
  const [projects, setProjects] = useState<ProjectListItem[] | null>(null)
  const [failed, setFailed] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  useEffect(() => {
    if (screen.kind !== 'list') return
    let cancelled = false
    projectsApi
      .list(filter)
      .then((loaded) => !cancelled && (setProjects(loaded), setFailed(false)))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setFailed(true)
      })
    return () => {
      cancelled = true
    }
  }, [filter, screen.kind, onSessionExpired])

  if (screen.kind === 'project') {
    return (
      <ProjectView
        key={screen.id}
        id={screen.id}
        notice={screen.notice}
        onBack={(message) => {
          setNotice(message ?? null)
          setScreen({ kind: 'list' })
        }}
        onEdit={(project) => setScreen({ kind: 'form', project })}
        onChanged={onChanged}
        onOpenTasks={onOpenTasks}
        onSessionExpired={onSessionExpired}
      />
    )
  }
  if (screen.kind === 'form') {
    return (
      <ProjectForm
        project={screen.project}
        user={user}
        onDone={(saved) => {
          if (saved) {
            forgetProject(saved.id)
            onChanged?.()
          }
          setScreen(saved ? { kind: 'project', id: saved.id, notice: leftBehind(saved.tasksMoved) } : screen.project ? { kind: 'project', id: screen.project.id } : { kind: 'list' })
        }}
        onSessionExpired={onSessionExpired}
      />
    )
  }

  const create = () => setScreen({ kind: 'form', project: null })
  return (
    <div className="team projects">
      <div className="team-head">
        <div>
          <h2>Proiecte</h2>
          <p className="muted">
            Lucrări mai mari, cu oamenii și grupurile lor. Vezi proiectele din care faci parte
            {user.role === 'manager' ? ' și pe cele cu oameni din departamentul tău' : user.role === 'admin' ? '; ca administrator le vezi pe toate' : ''}.
          </p>
        </div>
        {user.canCreateProjects && (
          <Button variant="primary" onClick={create}>
            <Icon name="plus" />
            Proiect nou
          </Button>
        )}
      </div>

      <div className="tabs" role="tablist" aria-label="Ce proiecte arăt">
        {FILTERS.map((f) => (
          <button key={f.value} type="button" role="tab" aria-selected={filter === f.value} onClick={() => setFilter(f.value)}>
            {f.label}
          </button>
        ))}
      </div>
      {notice && (
        <Banner tone="info" onClose={() => setNotice(null)}>
          {notice}
        </Banner>
      )}

      {failed ? (
        <EmptyState error title="Proiectele nu au putut fi încărcate">
          Reîncearcă puțin mai târziu.
        </EmptyState>
      ) : !projects ? (
        <TaskListSkeleton rows={3} />
      ) : projects.length === 0 ? (
        <EmptyState
          icon="board"
          title={filter === 'closed' ? 'Niciun proiect încheiat' : 'Niciun proiect'}
          action={
            user.canCreateProjects && filter !== 'closed' ? (
              <Button variant="primary" onClick={create}>
                <Icon name="plus" />
                Proiect nou
              </Button>
            ) : undefined
          }
        >
          {user.canCreateProjects
            ? 'Un proiect adună task-urile unei lucrări mai mari și le trimite doar oamenilor și grupurilor lui.'
            : 'Proiectele în care ești adăugat apar aici.'}
        </EmptyState>
      ) : (
        <ul className="project-list">
          {projects.map((project) => {
            const when = period(project.startDate, project.endDate)
            return (
              <li key={project.id}>
                <button type="button" className="project-card" onClick={() => setScreen({ kind: 'project', id: project.id })}>
                  <span className="project-card-head">
                    <span className="project-name">{project.name}</span>
                    {project.status === 'closed' && <span className="kind-badge">Încheiat</span>}
                    {project.isMember && <span className="kind-badge directory">Faci parte</span>}
                  </span>
                  {project.description && <span className="project-description">{project.description}</span>}
                  <span className="project-meta muted">
                    <span>
                      <Icon name="user" />
                      {project.lead ? project.lead.displayName : 'Fără responsabil'}
                    </span>
                    <span>
                      <Icon name="users" />
                      {countLabel(project.memberCount, 'membru', 'membri')}
                      {project.groupCount > 0 && ` · ${countLabel(project.groupCount, 'grup', 'grupuri')}`}
                    </span>
                    {when && (
                      <span>
                        <Icon name="calendar" />
                        {when}
                      </span>
                    )}
                  </span>
                </button>
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}

interface ViewProps {
  id: string
  /** Shown when the project opens: what a save just did. */
  notice?: string
  onBack: (message?: string) => void
  onEdit: (project: ProjectDetail) => void
  onChanged?: () => void
  onOpenTasks?: (project: { id: string; name: string }) => void
  onSessionExpired: () => void
}

/** One project: what it is, who is in it, and for whoever manages it, what can be done with it. */
function ProjectView({ id, notice: initialNotice, onBack, onEdit, onChanged, onOpenTasks, onSessionExpired }: ViewProps) {
  const [project, setProject] = useState<ProjectDetail | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState<string | null>(initialNotice ?? null)
  const [replacing, setReplacing] = useState(false)

  useEffect(() => {
    let cancelled = false
    projectsApi
      .get(id)
      .then((loaded) => !cancelled && setProject(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Proiectul nu a putut fi deschis.')
      })
    return () => {
      cancelled = true
    }
  }, [id, onSessionExpired])

  async function act(action: () => Promise<ProjectDetail | void>, failure: string, after?: string) {
    setBusy(true)
    setError(null)
    try {
      const result = await action()
      onChanged?.()
      if (result) setProject(result)
      else onBack(after)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(failure)
    } finally {
      setBusy(false)
    }
  }

  const back = (
    <button type="button" className="button ghost back-button" onClick={() => onBack()}>
      <Icon name="arrowLeft" />
      Toate proiectele
    </button>
  )
  if (!project) {
    return (
      <div className="team projects">
        {back}
        {error ? (
          <EmptyState error title="Proiectul nu a putut fi deschis">
            Poate a fost șters, sau nu mai faci parte din el.
          </EmptyState>
        ) : (
          <TaskListSkeleton rows={3} />
        )}
      </div>
    )
  }

  const when = period(project.startDate, project.endDate)
  return (
    <div className="team projects">
      {back}
      <div className="team-head">
        <div>
          <h2>
            {project.name} {project.status === 'closed' && <span className="kind-badge">Încheiat</span>}
          </h2>
          <p className="muted">
            {project.lead ? `Responsabil: ${project.lead.displayName}` : 'Fără responsabil'}
            {when && ` · ${when}`} · {countLabel(project.peopleCount, 'persoană', 'persoane')}
          </p>
        </div>
        <div className="project-actions">
          {onOpenTasks && (
            <Button variant="primary" onClick={() => onOpenTasks(project)}>
              <Icon name="inbox" />
              Task-urile proiectului
            </Button>
          )}
          {project.canManage && (
            <>
            <Button onClick={() => onEdit(project)} disabled={busy}>
              <Icon name="edit" />
              Editează
            </Button>
            {project.status === 'active' && project.people.length > 0 && (
              <Button onClick={() => setReplacing(true)} disabled={busy || replacing}>
                <Icon name="users" />
                Înlocuiește un membru
              </Button>
            )}
            {project.status === 'active' ? (
              <Button
                disabled={busy}
                onClick={() => {
                  if (window.confirm(`Închei proiectul „${project.name}”? Nu va mai primi task-uri noi; tot ce s-a lucrat în el rămâne.`))
                    void act(() => projectsApi.close(project.id), 'Proiectul nu a putut fi încheiat.')
                }}
              >
                <Icon name="checkCircle" />
                Încheie
              </Button>
            ) : (
              <Button disabled={busy} onClick={() => void act(() => projectsApi.reopen(project.id), 'Proiectul nu a putut fi redeschis.')}>
                <Icon name="arrowLeft" />
                Redeschide
              </Button>
            )}
            <Button
              variant="danger"
              disabled={busy}
              onClick={() => {
                if (window.confirm(`Ștergi proiectul „${project.name}”?`))
                  void act(() => projectsApi.remove(project.id), 'Proiectul nu a putut fi șters.', `Proiectul „${project.name}” a fost șters.`)
              }}
              aria-label={`Șterge proiectul ${project.name}`}
            >
              <Icon name="trash" />
            </Button>
            </>
          )}
        </div>
      </div>
      {error && <Banner onClose={() => setError(null)}>{error}</Banner>}
      {notice && (
        <Banner tone="info" onClose={() => setNotice(null)}>
          {notice}
        </Banner>
      )}
      {replacing && (
        <ReplaceMember
          project={project}
          onDone={(replaced, message) => {
            setReplacing(false)
            if (!replaced) return
            forgetProject(project.id)
            onChanged?.()
            setProject(replaced)
            setNotice(message)
          }}
          onSessionExpired={onSessionExpired}
        />
      )}

      {project.description && <p className="project-text">{project.description}</p>}

      <Milestones
        project={project}
        onChanged={(changed) => {
          forgetProject(project.id)
          setProject(changed)
        }}
        onSessionExpired={onSessionExpired}
      />

      <ProjectFiles projectId={project.id} onSessionExpired={onSessionExpired} />

      <section className="project-people" aria-label="Oamenii proiectului">
        <div>
          <h3>Membri</h3>
          {project.members.length === 0 ? (
            <p className="muted">Niciun membru adăugat pe nume.</p>
          ) : (
            <ul className="project-chips">
              {project.members.map((m) => (
                <li key={m.id} className="chip person">
                  <Icon name="user" />
                  {m.displayName}
                </li>
              ))}
            </ul>
          )}
        </div>
        <div>
          <h3>Grupuri</h3>
          {project.groups.length === 0 ? (
            <p className="muted">Niciun grup.</p>
          ) : (
            <ul className="project-chips">
              {project.groups.map((g) => (
                <li key={g.id} className="chip person">
                  <Icon name="users" />
                  {g.name}
                </li>
              ))}
            </ul>
          )}
        </div>
      </section>
      <p className="muted team-note">
        Creat {project.createdBy ? `de ${project.createdBy.displayName} ` : ''}pe {formatTimestamp(project.createdAt)}
        {project.closedAt && ` · încheiat pe ${formatTimestamp(project.closedAt)}`}.
      </p>
    </div>
  )
}

interface MilestonesProps {
  project: ProjectDetail
  onChanged: (project: ProjectDetail) => void
  onSessionExpired: () => void
}

/** "3 din 5 task-uri", "Niciun task încă". */
function milestoneCount(m: MilestoneProgress): string {
  const total = m.open + m.completed
  return total === 0 ? 'Niciun task încă' : `${m.completed} din ${tasksLabel(total)} finalizate`
}

/**
 * The project's steps, by due date, each with the progress of its tasks. Whoever manages an active project adds,
 * renames, moves and deletes them; tasks are linked to one from the task form.
 */
function Milestones({ project, onChanged, onSessionExpired }: MilestonesProps) {
  // The milestone being edited: 'new' for the form that adds one.
  const [editing, setEditing] = useState<string | null>(null)
  const [name, setName] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const canEdit = project.canManage && project.status === 'active'
  const milestones = project.milestones ?? []
  if (milestones.length === 0 && !canEdit) return null

  function start(milestone: MilestoneProgress | null) {
    setEditing(milestone?.id ?? 'new')
    setName(milestone?.name ?? '')
    setDueDate(milestone?.dueDate ?? '')
    setError(null)
  }

  async function run(action: () => Promise<ProjectDetail>, failure: string) {
    setSaving(true)
    setError(null)
    try {
      onChanged(await action())
      setEditing(null)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(failure)
    } finally {
      setSaving(false)
    }
  }

  function submit(e: FormEvent) {
    e.preventDefault()
    if (saving) return
    if (!name.trim()) {
      setError('Scrie numele etapei.')
      return
    }
    const body = { name: name.trim(), dueDate: dueDate || null }
    void run(
      () => (editing === 'new' ? projectsApi.addMilestone(project.id, body) : projectsApi.updateMilestone(project.id, editing!, body)),
      'Etapa nu a putut fi salvată.',
    )
  }

  const form = (
    <form className="milestone-form" onSubmit={submit} noValidate>
      <label className="field">
        <span>Nume</span>
        <input value={name} maxLength={150} onChange={(e) => (setError(null), setName(e.target.value))} placeholder="de ex. Analiză" autoFocus />
      </label>
      <label className="field">
        <span>Termen (opțional)</span>
        <input type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
      </label>
      <div className="reply-form-actions">
        <Button type="submit" variant="primary" loading={saving}>
          {editing === 'new' ? 'Adaugă' : 'Salvează'}
        </Button>
        <button type="button" className="button ghost" onClick={() => setEditing(null)} disabled={saving}>
          Anulează
        </button>
      </div>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </form>
  )

  return (
    <section className="project-milestones" aria-label="Etapele proiectului">
      <div className="project-milestones-head">
        <h3>Etape</h3>
        {canEdit && editing !== 'new' && (
          <Button onClick={() => start(null)} disabled={saving || milestones.length >= 50}>
            <Icon name="plus" />
            Etapă nouă
          </Button>
        )}
      </div>
      {milestones.length === 0 && editing !== 'new' && (
        <p className="muted">Împarte proiectul în etape cu termen, apoi leagă task-urile de ele din formularul task-ului.</p>
      )}
      {editing === 'new' && form}
      {milestones.length > 0 && (
        <ul className="milestone-list">
          {milestones.map((m) =>
            editing === m.id ? (
              <li key={m.id}>{form}</li>
            ) : (
              <li key={m.id} className={`milestone ${m.state}`}>
                <span className="milestone-name">
                  <Icon name="flag" size={15} />
                  {m.name}
                  {m.dueDate && <span className="muted">{formatDueDate(m.dueDate)}</span>}
                  {m.state === 'late' && <span className="risk-badge high">Întârziată</span>}
                  {m.state === 'done' && <span className="kind-badge">Finalizată</span>}
                </span>
                <span className="milestone-progress">
                  <span className="meter-track" aria-hidden="true">
                    <span className="meter-bar" style={{ width: `${m.progress}%` }} />
                  </span>
                  <span className="muted">
                    {milestoneCount(m)}
                    {m.overdue > 0 && ` · ${m.overdue === 1 ? 'unul întârziat' : `${m.overdue} întârziate`}`}
                  </span>
                </span>
                {canEdit ? (
                  <span className="milestone-actions">
                    <button type="button" className="button ghost" onClick={() => start(m)} aria-label={`Modifică etapa ${m.name}`} disabled={saving}>
                      <Icon name="edit" size={16} />
                    </button>
                    <button
                      type="button"
                      className="button ghost danger"
                      disabled={saving}
                      aria-label={`Șterge etapa ${m.name}`}
                      onClick={() => {
                        if (window.confirm(`Ștergi etapa „${m.name}”? Task-urile ei rămân în proiect, fără etapă.`))
                          void run(() => projectsApi.deleteMilestone(project.id, m.id), 'Etapa nu a putut fi ștearsă.')
                      }}
                    >
                      <Icon name="trash" size={16} />
                    </button>
                  </span>
                ) : (
                  <span />
                )}
              </li>
            ),
          )}
        </ul>
      )}
      {error && editing === null && <Banner onClose={() => setError(null)}>{error}</Banner>}
    </section>
  )
}

interface ReplaceProps {
  project: ProjectDetail
  /** The project after the change and what happened, or null when cancelled. */
  onDone: (project: ProjectDetail | null, message: string) => void
  onSessionExpired: () => void
}

/**
 * Replaces someone in the project: whoever comes in takes their place (as lead, or a member by name) and everything
 * they hold and created in it that is still open, those waiting in „De realocat” included.
 */
function ReplaceMember({ project, onDone, onSessionExpired }: ReplaceProps) {
  const [fromId, setFromId] = useState('')
  const [toId, setToId] = useState('')
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const from = project.people.find((p) => p.id === fromId)

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (saving) return
    if (!fromId || !toId) {
      setError('Alege pe cine înlocuiești și cine vine în locul lui.')
      return
    }
    setSaving(true)
    setError(null)
    try {
      const replaced = await projectsApi.replace(project.id, fromId, toId, note.trim() || null)
      const to = knownPerson(toId)?.displayName ?? 'noul membru'
      onDone(
        replaced,
        replaced.tasksMoved === 0
          ? `${to} l-a înlocuit pe ${from?.displayName}. Nu erau task-uri deschise de mutat.`
          : `${to} l-a înlocuit pe ${from?.displayName} și a primit ${countLabel(replaced.tasksMoved, 'task deschis', 'task-uri deschise')} din proiect.`,
      )
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 403) setError('Nu poți schimba oamenii acestui proiect.')
      else setError('Înlocuirea nu a putut fi făcută. Verifică alegerea și încearcă din nou.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <form className="group-form project-replace" onSubmit={submit} noValidate>
      <h3>Înlocuiește un membru</h3>
      <p className="muted">
        Noul membru îi ia locul în proiect și preia tot ce avea deschis aici: task-urile primite, cele create de el și cele rămase la „De realocat”. Ce
        a rezolvat rămâne la el. În istoricul fiecărui task rămâne pasul.
      </p>
      <label className="field">
        <span>Pe cine înlocuiești</span>
        <select value={fromId} onChange={(e) => (setError(null), setFromId(e.target.value))} autoFocus>
          <option value="">Alege o persoană</option>
          {project.people.map((p) => (
            <option key={p.id} value={p.id}>
              {p.displayName}
              {project.lead?.id === p.id ? ' (responsabil)' : ''}
            </option>
          ))}
        </select>
      </label>
      <div className="field">
        <span>Cine vine în locul lui</span>
        <TargetPicker
          groups={[]}
          exclude={fromId ? [fromId] : []}
          value={toId}
          onChange={(value) => (setError(null), setToId(value))}
          label="Cine vine în locul lui"
          placeholder="Caută o persoană"
        />
      </div>
      <label className="field">
        <span>Mesaj (opțional)</span>
        <textarea value={note} maxLength={500} rows={2} onChange={(e) => setNote(e.target.value)} placeholder="Ajunge în emailul noului membru și în istoric" />
      </label>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      <div className="reply-form-actions">
        <Button type="submit" variant="primary" loading={saving}>
          Înlocuiește
        </Button>
        <button type="button" className="button ghost" onClick={() => onDone(null, '')} disabled={saving}>
          Anulează
        </button>
      </div>
    </form>
  )
}

interface FormProps {
  /** Null for a new project. */
  project: ProjectDetail | null
  user: User
  /** The saved project, or null when cancelled. */
  onDone: (saved: ProjectDetail | null) => void
  onSessionExpired: () => void
}

/** Creates or edits a project: its name and description, lead, period, people and groups. */
function ProjectForm({ project, user, onDone, onSessionExpired }: FormProps) {
  const [name, setName] = useState(project?.name ?? '')
  const [description, setDescription] = useState(project?.description ?? '')
  const [leadId, setLeadId] = useState(project?.lead?.id ?? (project ? '' : user.id))
  const [startDate, setStartDate] = useState(project?.startDate ?? '')
  const [endDate, setEndDate] = useState(project?.endDate ?? '')
  const [members, setMembers] = useState<UserSummary[]>(project?.members ?? [])
  const [groups, setGroups] = useState<GroupSummary[]>(project?.groups ?? [])
  const [allGroups, setAllGroups] = useState<GroupListItem[]>([])
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    // The lead and the members are shown by name in the pickers.
    rememberPeople([user, project?.lead, ...(project?.members ?? [])])
    groupsApi.list().then(setAllGroups).catch(() => setAllGroups([]))
  }, [user, project])

  function add(value: string) {
    if (!value) return
    setError(null)
    if (value.startsWith(GROUP_PREFIX)) {
      const group = allGroups.find((g) => `${GROUP_PREFIX}${g.id}` === value)
      if (group && !groups.some((g) => g.id === group.id)) setGroups([...groups, group])
    } else {
      const person = knownPerson(value)
      if (person && !members.some((m) => m.id === person.id)) setMembers([...members, person])
    }
  }

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (saving) return
    if (!name.trim()) {
      setError('Scrie numele proiectului.')
      return
    }
    if (startDate && endDate && endDate < startDate) {
      setError('Data de sfârșit nu poate fi înaintea celei de început.')
      return
    }
    const body: SaveProject = {
      name: name.trim(),
      description: description.trim() || null,
      leadId: leadId || null,
      startDate: startDate || null,
      endDate: endDate || null,
      memberIds: members.map((m) => m.id),
      groupIds: groups.map((g) => g.id),
    }
    setSaving(true)
    setError(null)
    try {
      onDone(project ? await projectsApi.update(project.id, body) : await projectsApi.create(body))
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 400 && err.message.includes('already'))
        setError('Există deja un proiect cu acest nume.')
      else if (err instanceof ApiError && err.status === 403) setError('Nu poți modifica acest proiect.')
      else setError('Proiectul nu a putut fi salvat. Verifică datele și încearcă din nou.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="team projects">
      <button type="button" className="button ghost back-button" onClick={() => onDone(null)}>
        <Icon name="arrowLeft" />
        {project ? 'Înapoi la proiect' : 'Toate proiectele'}
      </button>
      <form className="group-form project-form" onSubmit={submit} noValidate>
        <h3>{project ? `Editează „${project.name}”` : 'Proiect nou'}</h3>
        <label className="field">
          <span>Nume</span>
          <input
            value={name}
            maxLength={150}
            onChange={(e) => {
              setError(null)
              setName(e.target.value)
            }}
            placeholder="de ex. Lansare ofertă 2027"
            autoFocus
          />
        </label>
        <label className="field">
          <span>Descriere (opțional)</span>
          <textarea value={description} maxLength={4000} rows={4} onChange={(e) => setDescription(e.target.value)} placeholder="Ce urmărește proiectul" />
        </label>
        <div className="project-form-row">
          <div className="field">
            <span>Responsabil</span>
            <TargetPicker
              groups={[]}
              value={leadId}
              onChange={setLeadId}
              label="Responsabilul proiectului"
              placeholder="Caută o persoană"
            />
          </div>
          <label className="field">
            <span>Început (opțional)</span>
            <input type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} />
          </label>
          <label className="field">
            <span>Sfârșit (opțional)</span>
            <input type="date" value={endDate} min={startDate || undefined} onChange={(e) => setEndDate(e.target.value)} />
          </label>
        </div>

        <fieldset className="project-members">
          <legend>
            Oameni și grupuri{' '}
            <span className="muted">
              · {countLabel(members.length, 'persoană', 'persoane')}, {countLabel(groups.length, 'grup', 'grupuri')}
            </span>
          </legend>
          <p className="muted">Task-urile proiectului pot fi date doar lor. Membrii unui grup fac parte din proiect cât timp sunt în grup.</p>
          <TargetPicker
            groups={allGroups.filter((g) => !groups.some((chosen) => chosen.id === g.id))}
            exclude={members.map((m) => m.id)}
            value=""
            onChange={add}
            label="Adaugă o persoană sau un grup"
            placeholder="Caută o persoană sau un grup"
          />
          {(members.length > 0 || groups.length > 0) && (
            <ul className="project-chips">
              {groups.map((g) => (
                <li key={g.id} className="chip person">
                  <Icon name="users" />
                  {g.name}
                  <button type="button" onClick={() => setGroups(groups.filter((x) => x.id !== g.id))} aria-label={`Scoate grupul ${g.name}`}>
                    <Icon name="close" />
                  </button>
                </li>
              ))}
              {members.map((m) => (
                <li key={m.id} className="chip person">
                  <Icon name="user" />
                  {m.displayName}
                  <button type="button" onClick={() => setMembers(members.filter((x) => x.id !== m.id))} aria-label={`Scoate pe ${m.displayName}`}>
                    <Icon name="close" />
                  </button>
                </li>
              ))}
            </ul>
          )}
        </fieldset>

        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        <div className="reply-form-actions">
          <Button type="submit" variant="primary" loading={saving}>
            {project ? 'Salvează' : 'Creează proiectul'}
          </Button>
          <button type="button" className="button ghost" onClick={() => onDone(null)} disabled={saving}>
            Anulează
          </button>
        </div>
      </form>
    </div>
  )
}
