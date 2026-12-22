import { useEffect, useState } from 'react'
import { usersApi, type UserSummary } from '../api/users'

// People are searched on the server, a few at a time, instead of downloading every account when the app opens.
// What the searches and the task lists bring back is kept here, so a chosen person can be named later.

/** How many people the server returns for one search (UsersController.SearchLimit). */
export const SEARCH_LIMIT = 20

/** Lower-cased and without diacritics, so "stefan" finds "Ștefan". */
export const fold = (text: string) =>
  text
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()

const known = new Map<string, UserSummary>()

/** Keeps people seen anywhere (search results, a task's assignee), so they can be named by id. */
export function rememberPeople(people: Iterable<UserSummary | null | undefined>) {
  for (const person of people) if (person) known.set(person.id, person)
}

/** A person seen earlier in this visit, by id. */
export const knownPerson = (id: string): UserSummary | undefined => known.get(id)

const searches = new Map<string, Promise<UserSummary[]>>()
const answered = new Map<string, UserSummary[]>()
const MAX_CACHED = 100

const matches = (person: UserSummary, needle: string) =>
  fold(person.displayName).includes(needle) || fold(person.email).includes(needle)

/**
 * The people whose name or email contains the text. When a shorter search already returned everyone it matched
 * (fewer than the limit), the answer is filtered from it instead of asking again.
 */
export function searchPeople(text: string): Promise<UserSummary[]> {
  const needle = fold(text.trim())
  if (!needle) return Promise.resolve([])
  for (let length = needle.length; length > 0; length--) {
    const shorter = answered.get(needle.slice(0, length))
    if (shorter && shorter.length < SEARCH_LIMIT) return Promise.resolve(shorter.filter((p) => matches(p, needle)))
  }
  let pending = searches.get(needle)
  if (!pending) {
    pending = usersApi.search(needle).then(
      (found) => {
        rememberPeople(found)
        if (answered.size >= MAX_CACHED) answered.clear()
        answered.set(needle, found)
        return found
      },
      (error: unknown) => {
        searches.delete(needle)
        throw error
      },
    )
    if (searches.size >= MAX_CACHED) searches.clear()
    searches.set(needle, pending)
  }
  return pending
}

/** Searches as the user types, after a short pause. `results` belong to `text`; `searching` while waiting. */
export function usePeopleSearch(text: string, enabled = true) {
  const needle = enabled ? fold(text.trim()) : ''
  const [state, setState] = useState<{ needle: string; results: UserSummary[]; failed: boolean }>({
    needle: '',
    results: [],
    failed: false,
  })

  useEffect(() => {
    if (!needle) return
    let cancelled = false
    const timer = setTimeout(() => {
      searchPeople(needle).then(
        (results) => !cancelled && setState({ needle, results, failed: false }),
        () => !cancelled && setState({ needle, results: [], failed: true }),
      )
    }, 150)
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [needle])

  const current = state.needle === needle && needle !== ''
  return {
    results: current ? state.results : [],
    searching: needle !== '' && !current,
    failed: current && state.failed,
  }
}
