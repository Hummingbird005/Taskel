import { ApiError } from '../api/client'
import type { TaskItem } from '../api/tasks'
import { tasksLabel } from './text'

/** How many of the tasks that hold back a reassignment are named; the rest are counted. */
const NAMED_TASKS = 3

/** Why nothing was given: the tasks in projects the chosen person is not in, and what to do about them. */
export function outsideProjectMessage(tasks: TaskItem[], chosen: number, person: string, asAdmin = false): string {
  // Administrators do not change a project's people.
  const add = asAdmin ? 'Cere responsabilului să adauge persoana în proiect' : 'Adaugă persoana în proiect'
  const nothing = chosen > 1 ? ' Niciun task nu a fost dat.' : ''
  if (tasks.length === 1) {
    const [{ title, project }] = tasks
    const fix = `${add} sau ${chosen > 1 ? 'debifează task-ul' : 'alege pe altcineva'}.`
    return `„${title}” e în proiectul „${project?.name}”, din care ${person} nu face parte.${nothing} ${fix}`
  }
  const named = tasks.slice(0, NAMED_TASKS).map((t) => `„${t.title}” (${t.project?.name})`).join(', ')
  const more = tasks.length > NAMED_TASKS ? ` și încă ${tasks.length - NAMED_TASKS}` : ''
  const fix = `${add} sau ${chosen > tasks.length ? 'debifează aceste task-uri' : 'alege pe altcineva'}.`
  return `${tasksLabel(tasks.length)} sunt în proiecte din care ${person} nu face parte: ${named}${more}.${nothing} ${fix}`
}

/** A task distributed to colleagues waits for their answers, and stays with whoever distributed it until then. */
export const waitsForAnswers = (task: TaskItem) => task.waitingReason?.startsWith('Distribuit către ') ?? false

/** Why a manager's reassignment of tasks people hold was refused, in words. */
export function reassignError(err: unknown, tasks: TaskItem[], person: string): string {
  if (err instanceof ApiError) {
    const named = (field: string) => tasks.filter((t) => err.fieldErrors[field]?.includes(t.id))
    const outside = named('OutsideProject')
    if (outside.length > 0) return outsideProjectMessage(outside, tasks.length, person)
    const waiting = named('WaitingForAnswers')
    if (waiting.length > 0)
      return `${waiting.map((t) => `„${t.title}”`).join(', ')}: așteaptă răspunsurile colegilor cărora le-a fost distribuit și nu poate fi realocat până atunci.`
    const [reason] = err.fieldErrors.AssigneeId ?? []
    if (reason?.includes('on leave')) return `${person} este în concediu, iar înlocuitorul are deja task-ul. Alege pe altcineva.`
    if (reason?.includes('distributed')) return `${person} a distribuit task-ul și așteaptă răspunsul la el. Alege pe altcineva.`
    if (reason?.includes('already with')) return `${person} are deja task-ul. Reîncarcă pagina.`
    if (err.status === 409 || err.status === 404 || err.status === 403)
      return 'Task-ul s-a schimbat între timp: a fost finalizat sau nu mai e la aceeași persoană. Reîncarcă pagina.'
  }
  return 'Realocarea nu a reușit. Încearcă din nou.'
}
