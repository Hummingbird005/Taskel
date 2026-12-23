/**
 * The long lists in the sidebar (projects and tags): how many to list, which ones, and whether their section is folded.
 * Up to a limit every item is listed; past it, only the busiest until the user asks for the rest, and past a second
 * limit the full list gets a search field.
 */

export interface ListLimits {
  /** Up to this many items the section lists them all. */
  shown: number
  /** With more items than this, the full list gets a search field. */
  searchFrom: number
}

export const TAG_LIMITS: ListLimits = { shown: 8, searchFrom: 12 }
export const PROJECT_LIMITS: ListLimits = { shown: 6, searchFrom: 10 }

/** The storage key that remembers a folded section. */
export type SectionKey = 'taskel.navTagsCollapsed' | 'taskel.navProjectsCollapsed'

/** Whether the user folded a section; open when they never did, or storage is not available. */
export function loadCollapsed(key: SectionKey): boolean {
  try {
    return localStorage.getItem(key) === '1'
  } catch {
    return false
  }
}

export function saveCollapsed(key: SectionKey, collapsed: boolean) {
  try {
    if (collapsed) localStorage.setItem(key, '1')
    else localStorage.removeItem(key)
  } catch {
    // Storage unavailable (private mode): the choice lasts until the page reloads.
  }
}

const fold = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('ro')

export interface ListItem {
  /** What tells the item apart: the tag itself, or the project's id. */
  key: string
  /** What the search matches and the busiest tie-break sorts by. */
  label: string
  /** The user's open tasks in it. */
  open: number
}

export interface VisibleItems<T> {
  /** The items to list, in the order they came. */
  shown: T[]
  /** How many items the short list leaves out (0 when everything is listed). */
  hidden: number
}

/**
 * Which items a section lists. With few items, all of them. With many, the short list holds the busiest
 * (most open tasks, then alphabetically), plus the open one if it is not among them; the full list holds every item
 * matching the search, ignoring case and diacritics.
 */
export function visibleItems<T extends ListItem>(
  items: T[],
  limits: ListLimits,
  options: { expanded: boolean; query?: string; active?: string },
): VisibleItems<T> {
  if (items.length <= limits.shown) return { shown: items, hidden: 0 }
  if (options.expanded) {
    const q = fold(options.query?.trim() ?? '')
    return { shown: q ? items.filter((i) => fold(i.label).includes(q)) : items, hidden: 0 }
  }
  const busiest = new Set(
    [...items]
      .sort((a, b) => b.open - a.open || a.label.localeCompare(b.label))
      .slice(0, limits.shown)
      .map((i) => i.key),
  )
  if (options.active) busiest.add(options.active)
  const shown = items.filter((i) => busiest.has(i.key))
  return { shown, hidden: items.length - shown.length }
}
