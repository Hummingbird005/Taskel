import type { TagCount } from './taskViews'

/** Up to this many tags the sidebar lists them all; past it, only the busiest ones until the user asks for the rest. */
export const TAGS_SHOWN = 8
/** With more tags than this, the full list gets a search field. */
export const TAGS_SEARCH_FROM = 12

const COLLAPSED_KEY = 'taskel.navTagsCollapsed'

/** Whether the user folded the Etichete section; open when they never did, or storage is not available. */
export function loadTagsCollapsed(): boolean {
  try {
    return localStorage.getItem(COLLAPSED_KEY) === '1'
  } catch {
    return false
  }
}

export function saveTagsCollapsed(collapsed: boolean) {
  try {
    if (collapsed) localStorage.setItem(COLLAPSED_KEY, '1')
    else localStorage.removeItem(COLLAPSED_KEY)
  } catch {
    // Storage unavailable (private mode): the choice lasts until the page reloads.
  }
}

const fold = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('ro')

export interface VisibleTags {
  /** The tags to list, alphabetically. */
  shown: TagCount[]
  /** How many tags the short list leaves out (0 when everything is listed). */
  hidden: number
}

/**
 * Which tags the sidebar lists. With few tags, all of them. With many, the short list holds the busiest
 * {@link TAGS_SHOWN} (most open tasks, then alphabetically), plus the open one if it is not among them; the full list
 * holds every tag matching the search, ignoring case and diacritics.
 */
export function visibleTags(tags: TagCount[], options: { expanded: boolean; query?: string; active?: string }): VisibleTags {
  if (tags.length <= TAGS_SHOWN) return { shown: tags, hidden: 0 }
  if (options.expanded) {
    const q = fold(options.query?.trim() ?? '')
    return { shown: q ? tags.filter((t) => fold(t.tag).includes(q)) : tags, hidden: 0 }
  }
  const busiest = new Set(
    [...tags]
      .sort((a, b) => b.open - a.open || a.tag.localeCompare(b.tag))
      .slice(0, TAGS_SHOWN)
      .map((t) => t.tag)
  )
  if (options.active) busiest.add(options.active)
  const shown = tags.filter((t) => busiest.has(t.tag))
  return { shown, hidden: tags.length - shown.length }
}
