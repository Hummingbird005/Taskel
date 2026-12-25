import type { TaskItem } from '../api/tasks'
import { formatTimestamp } from './dates'

export interface TakeoverMark {
  /** The short text of the chip: "Preluat de la Ana Pop". */
  label: string
  /** The whole story, for the tooltip: from whom, when and how. */
  title: string
}

const HOW: Record<NonNullable<TaskItem['takenOver']>['how'], string> = {
  reassigned: 'a fost preluat din De realocat',
  projectReplacement: 'a fost preluat la înlocuirea în proiect',
  byManager: 'managerul l-a dat altcuiva',
}

/**
 * The mark of a task a manager took from the person who held it, from De realocat, by replacing them in its
 * project, or directly. Null when it never changed hands that way, or is back with that same person.
 */
export function takeoverMark(task: TaskItem): TakeoverMark | null {
  const taken = task.takenOver
  if (!taken) return null
  const holder = task.assignee ?? (task.group ? null : task.createdBy)
  if (holder?.id === taken.from.id) return null
  const how = HOW[taken.how]
  return {
    label: `Preluat de la ${taken.from.displayName}`,
    title: `A fost la ${taken.from.displayName} până pe ${formatTimestamp(taken.at)}, când ${how}.`,
  }
}
