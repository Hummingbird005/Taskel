import type { UserAbsence } from '../api/users'
import { formatDay } from './dates'

/** What happens to a task given to someone on leave, as a sentence; null when they are not on leave. */
export function awayText(name: string, absence: UserAbsence): string | null {
  if (!absence.until) return null
  const away = `${name} e în concediu până pe ${formatDay(absence.until)}`
  if (absence.goesTo) return `${away}. Task-ul ajunge la ${absence.goesTo.displayName}.`
  switch (absence.kept) {
    case 'substituteAway':
      return `${away}, la fel și înlocuitorul. Task-ul rămâne la ${name}.`
    case 'substituteOutsideProject':
      return `${away}, iar înlocuitorul nu e în proiect. Task-ul rămâne la ${name}.`
    case 'youAreSubstitute':
      return `${away}, iar înlocuitorul ești chiar tu. Task-ul rămâne la ${name}.`
    default:
      return `${away} și nu are înlocuitor. Task-ul rămâne la ${name}.`
  }
}
