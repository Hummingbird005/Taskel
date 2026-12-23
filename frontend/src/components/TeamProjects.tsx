import type { ProjectRiskReason, ProjectWorkload } from '../api/team'
import { formatDueDate } from '../lib/dates'
import { countLabel, tasksLabel } from '../lib/text'
import Icon from './Icon'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { TaskListSkeleton } from './ui/Skeleton'

interface Props {
  /** Null while loading. */
  projects: ProjectWorkload[] | null
  failed: boolean
  today: string
  /** Shows the department's load on this project's tasks only. */
  onShowLoad: (projectId: string) => void
  /** Opens the project's list of tasks. */
  onOpenProject?: (project: { id: string; name: string }) => void
}

/** Why the project is at risk, in words. */
function reasonText(reason: ProjectRiskReason, project: ProjectWorkload): string {
  switch (reason) {
    case 'overdue':
      return project.overdue === 1 ? 'un task întârziat' : `${project.overdue} task-uri întârziate`
    case 'pastEnd':
      return 'termenul proiectului a trecut, cu task-uri deschise'
    case 'milestoneLate':
      return project.lateMilestones === 1 ? 'o etapă întârziată' : `${project.lateMilestones} etape întârziate`
    case 'endNear':
      return `${project.daysLeft === 0 ? 'se încheie azi' : project.daysLeft === 1 ? 'se încheie mâine' : `se încheie în ${project.daysLeft} zile`}, cu ${project.open} din ${project.open + project.completed} task-uri deschise`
  }
}

/** Capitalized, with a full stop. */
function sentence(text: string): string {
  return `${text.charAt(0).toLocaleUpperCase('ro')}${text.slice(1)}.`
}

/** "Se încheie pe 31 mar. (în 98 de zile)", or nothing. */
function endText(project: ProjectWorkload): string | null {
  if (!project.endDate || project.daysLeft === null) return null
  const when = formatDueDate(project.endDate)
  if (project.status === 'closed') return `Termen ${when}`
  if (project.daysLeft < 0) return `Termen ${when}, trecut de ${countLabel(-project.daysLeft, 'zi', 'zile')}`
  if (project.daysLeft === 0) return `Termen azi`
  return `Termen ${when}, peste ${countLabel(project.daysLeft, 'zi', 'zile')}`
}

/**
 * Echipă → Proiecte: the projects the department's people are in, those at risk first, each with its figures, its
 * nearest due dates and each person's load. A manager not in a project sees their department's part of it.
 */
export default function TeamProjects({ projects, failed, today, onShowLoad, onOpenProject }: Props) {
  if (failed)
    return (
      <EmptyState error title="Proiectele nu au putut fi încărcate">
        Reîncarcă pagina și încearcă din nou.
      </EmptyState>
    )
  if (!projects) return <TaskListSkeleton rows={3} />
  if (projects.length === 0)
    return (
      <EmptyState icon="folder" title="Niciun proiect activ">
        Aici apar proiectele active în care sunt oameni din departament, cu încărcarea și riscul fiecăruia.
      </EmptyState>
    )

  return (
    <div className="team-projects">
      <p className="muted">
        Proiectele active cu oameni din departament, cele în risc primele. Pe cele din care faci parte le vezi întregi; pe celelalte, doar task-urile
        departamentului.
      </p>
      <ul className="team-project-list">
        {projects.map((project) => {
          const end = endText(project)
          return (
            <li key={project.id} className={`team-project risk-${project.risk}`}>
              <header className="team-project-head">
                <div>
                  <h3>
                    {project.name}
                    {project.risk === 'high' && (
                      <span className="risk-badge high">
                        <Icon name="alert" size={13} />
                        În risc
                      </span>
                    )}
                    {project.risk === 'watch' && <span className="risk-badge watch">De urmărit</span>}
                  </h3>
                  <p className="muted">
                    {project.lead ? `Responsabil: ${project.lead.displayName}` : 'Fără responsabil'}
                    {end && ` · ${end}`}
                    {project.department && ` · doar ${project.department}`}
                  </p>
                </div>
                <div className="project-actions">
                  <Button onClick={() => onShowLoad(project.id)}>
                    <Icon name="users" />
                    Încărcarea
                  </Button>
                  {onOpenProject && (
                    <Button onClick={() => onOpenProject(project)}>
                      <Icon name="inbox" />
                      Task-urile
                    </Button>
                  )}
                </div>
              </header>
              {project.riskReasons.length > 0 && (
                <p className={`risk-reasons ${project.risk}`}>{sentence(project.riskReasons.map((r) => reasonText(r, project)).join('; '))}</p>
              )}

              <div className="team-project-progress">
                <span className="meter-track" aria-hidden="true">
                  <span className="meter-bar" style={{ width: `${project.progress}%` }} />
                </span>
                <span className="muted">
                  {project.open + project.completed === 0
                    ? 'Niciun task încă'
                    : `${project.progress}% finalizat · ${project.completed} din ${project.open + project.completed}`}
                </span>
              </div>
              {project.nextMilestone && (
                <p className="team-project-milestone">
                  <Icon name="flag" size={15} />
                  <span>
                    Etapa următoare: <b>{project.nextMilestone.name}</b>
                    {project.nextMilestone.dueDate && `, ${formatDueDate(project.nextMilestone.dueDate)}`} · {project.nextMilestone.progress}% finalizat
                    {project.nextMilestone.state === 'late' && ' · întârziată'}
                  </span>
                </p>
              )}
              <dl className="team-project-figures">
                <div>
                  <dt>Deschise</dt>
                  <dd>{project.open}</dd>
                </div>
                <div className={project.overdue > 0 ? 'danger' : ''}>
                  <dt>Întârziate</dt>
                  <dd>{project.overdue}</dd>
                </div>
                <div>
                  <dt>Următoarele 7 zile</dt>
                  <dd>{project.dueNext7Days}</dd>
                </div>
                <div>
                  <dt>Rezolvate, 30 de zile</dt>
                  <dd>{project.completedLast30Days}</dd>
                </div>
              </dl>

              <div className="team-project-detail">
                <section aria-label={`Termene apropiate în ${project.name}`}>
                  <h4>Termene apropiate</h4>
                  {project.upcoming.length === 0 ? (
                    <p className="muted">Niciun task deschis cu termen de azi încolo.</p>
                  ) : (
                    <ul>
                      {project.upcoming.map((t) => (
                        <li key={t.id}>
                          <span className={t.dueDate === today ? 'due today' : 'due'}>{t.dueDate === today ? 'Azi' : formatDueDate(t.dueDate)}</span>
                          <span className="title">{t.title}</span>
                          {t.responsible && <span className="muted">{t.responsible.displayName}</span>}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>
                <section aria-label={`Oamenii din ${project.name}`}>
                  <h4>Pe oameni</h4>
                  {project.people.length === 0 ? (
                    <p className="muted">Nimeni nu are task-uri deschise în proiect.</p>
                  ) : (
                    <ul>
                      {project.people.map((p) => (
                        <li key={p.user.id}>
                          <span className="title">{p.user.displayName}</span>
                          <span className="muted">{tasksLabel(p.open)}</span>
                          {p.overdue > 0 && (
                            <span className="chip overdue">
                              <Icon name="alert" size={13} />
                              {p.overdue}
                              <span className="visually-hidden">{p.overdue === 1 ? ' întârziat' : ' întârziate'}</span>
                            </span>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>
              </div>
            </li>
          )
        })}
      </ul>
    </div>
  )
}
