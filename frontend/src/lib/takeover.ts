import type { TaskItem } from '../api/tasks'
import { formatTimestamp } from './dates'

export interface TakeoverMark {
  /** The short text of the chip: "Preluat de la Ana Pop". */
  label: string
  /** The whole story, for the tooltip: from whom, when and how. */
  title: string
}

/**
 * The mark of a task a manager took from the person who held it, from De realocat or by replacing them in its
 * project. Null when it never changed hands that way, or is back with that same person.
 */
export function takeoverMark(task: TaskItem): TakeoverMark | null {
  const taken = task.takenOver
  if (!taken) return null
  const holder = task.assignee ?? (task.group ? null : task.createdBy)
  if (holder?.id === taken.from.id) return null
  const how = taken.how === 'projectReplacement' ? 'la înlocuirea în proiect' : 'din De realocat'
  return {
    label: `Preluat de la ${taken.from.displayName}`,
    title: `A fost la ${taken.from.displayName} până pe ${formatTimestamp(taken.at)}, când a fost preluat ${how}.`,
  }
}
