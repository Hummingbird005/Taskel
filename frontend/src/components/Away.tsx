import { useEffect, useState } from 'react'
import { usersApi, type UserAbsence, type UserSummary } from '../api/users'
import { awayText } from '../lib/absence'
import { formatDay } from '../lib/dates'
import { knownPerson } from '../lib/people'
import Icon from './Icon'

/** "în concediu", next to the name of someone on leave; nothing for the others. */
export function AwayMark({ user }: { user: Pick<UserSummary, 'awayUntil'> | null | undefined }) {
  if (!user?.awayUntil) return null
  return (
    <span className="away-mark" title={`În concediu până pe ${formatDay(user.awayUntil)}`}>
      în concediu
    </span>
  )
}

/**
 * Before a task is given: which of the chosen people are on leave, and who gets it instead. The server is asked, as
 * the answer depends on the project and on who gives the task.
 */
export function AwayNotice({ userIds, projectId }: { userIds: string[]; projectId?: string | null }) {
  const [answers, setAnswers] = useState<Record<string, UserAbsence>>({})
  const keys = userIds.map((id) => `${id}|${projectId ?? ''}`).join(',')

  useEffect(() => {
    if (!keys) return
    let cancelled = false
    for (const key of keys.split(',')) {
      const [userId, project] = key.split('|')
      usersApi
        .absence(userId, project || null)
        .then((answer) => {
          if (!cancelled) setAnswers((prev) => ({ ...prev, [key]: answer }))
        })
        .catch(() => {
          // A convenience only: without an answer there is simply no notice.
        })
    }
    return () => {
      cancelled = true
    }
  }, [keys])

  return userIds.map((id) => {
    const answer = answers[`${id}|${projectId ?? ''}`]
    const text = answer && awayText(knownPerson(id)?.displayName ?? 'Persoana', answer)
    return text ? (
      <output key={id} className="composer-warning">
        <Icon name="umbrella" size={15} />
        {text}
      </output>
    ) : null
  })
}
