import { useEffect, useState } from 'react'
import { absenceApi, type Absence } from '../api/absence'
import { formatDay } from '../lib/dates'
import { tasksLabel } from '../lib/text'
import Banner from './ui/Banner'

function textOf(absence: Absence): string | null {
  if (absence.summary) {
    const n = absence.summary.length
    return `Bine ai revenit! Cât ai lipsit, ${n === 1 ? 'un task a ajuns' : `${tasksLabel(n)} au ajuns`} la înlocuitor.`
  }
  if (!absence.active || !absence.until) return null
  const { substitute } = absence
  return (
    `Ești în concediu până pe ${formatDay(absence.until)}. ` +
    (substitute && !substitute.hasLeft
      ? `Task-urile noi ajung la ${substitute.displayName}.`
      : 'Nu ai înlocuitor: task-urile noi rămân la tine.')
  )
}

/** Tells the user, on any page, that they are on leave, so that an early return is not forgotten, and on return
 * what their substitute got. */
export default function AbsenceNotice({ closed, onClose, onOpen }: { closed: string | null; onClose: (text: string) => void; onOpen: () => void }) {
  const [text, setText] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    function check() {
      absenceApi
        .get()
        .then((absence) => {
          if (!cancelled) setText(textOf(absence))
        })
        .catch(() => {})
    }
    check()
    window.addEventListener('focus', check)
    return () => {
      cancelled = true
      window.removeEventListener('focus', check)
    }
  }, [])

  if (!text || text === closed) return null
  return (
    <Banner tone="info" onClose={() => onClose(text)}>
      {text}{' '}
      <button type="button" className="link" onClick={onOpen}>
        {text.startsWith('Bine') ? 'Vezi rezumatul' : 'Deschide Concediu'}
      </button>
    </Banner>
  )
}
