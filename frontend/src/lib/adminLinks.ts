/** The administration is a page of its own, next to Taskel's; its sections are in the address, after `#`. */
export const ADMIN_PAGE = '/admin.html'

export type AdminSection = 'stare' | 'utilizatori' | 'setari' | 'jurnal'

export const ADMIN_SECTIONS: readonly AdminSection[] = ['stare', 'utilizatori', 'setari', 'jurnal']

/** The section an address names; the first one when it names none. */
export function sectionOf(hash: string): AdminSection {
  const name = hash.replace(/^#/, '')
  return ADMIN_SECTIONS.find((section) => section === name) ?? 'stare'
}

const RETURN_KEY = 'taskel.returnToAdmin'

/** Keycloak brings everyone back to Taskel's own page: remembers that this sign-in was for the administration. */
export function returnToAdminAfterSignIn(location: Pick<Location, 'pathname' | 'hash'>, storage: Storage) {
  if (location.pathname === ADMIN_PAGE) storage.setItem(RETURN_KEY, sectionOf(location.hash))
}

/** Forgets it: the administration was reached. */
export function reachedAdmin(storage: Storage) {
  storage.removeItem(RETURN_KEY)
}

/**
 * Where an administrator who opened Taskel's own page was in fact going: the administration, from an older email
 * (`?view=settings`), from its short address (`/admin`), or after signing in with Keycloak there. Otherwise null.
 */
export function adminPageFromLink(location: Pick<Location, 'pathname' | 'search'>, storage: Storage): string | null {
  if (new URLSearchParams(location.search).get('view') === 'settings') return `${ADMIN_PAGE}#setari`
  if (/^\/admin\/?$/.test(location.pathname)) return ADMIN_PAGE
  const section = storage.getItem(RETURN_KEY)
  return section ? `${ADMIN_PAGE}#${sectionOf(section)}` : null
}
