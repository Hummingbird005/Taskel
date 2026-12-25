import { describe, expect, it } from 'vitest'
import { adminPageFromLink, reachedAdmin, returnToAdminAfterSignIn, sectionOf } from './adminLinks'

function storage(): Storage {
  const items = new Map<string, string>()
  return {
    getItem: (key: string) => items.get(key) ?? null,
    setItem: (key: string, value: string) => void items.set(key, value),
    removeItem: (key: string) => void items.delete(key),
  } as Storage
}

const at = (pathname: string, search = '') => ({ pathname, search })

describe('sectionOf', () => {
  it('reads the section, and opens the first for anything else', () => {
    expect(sectionOf('#jurnal')).toBe('jurnal')
    expect(sectionOf('')).toBe('stare')
    expect(sectionOf('#altceva')).toBe('stare')
  })
})

describe('adminPageFromLink', () => {
  it('sends the links of older emails and the short address to the administration', () => {
    expect(adminPageFromLink(at('/', '?view=settings'), storage())).toBe('/admin.html#setari')
    expect(adminPageFromLink(at('/', '?view=reassign'), storage())).toBe('/admin.html#realocat')
    expect(adminPageFromLink(at('/admin'), storage())).toBe('/admin.html')
    expect(adminPageFromLink(at('/admin/'), storage())).toBe('/admin.html')
  })

  it('leaves everything else in Taskel', () => {
    expect(adminPageFromLink(at('/'), storage())).toBeNull()
    expect(adminPageFromLink(at('/', '?view=reassign'), storage(), true)).toBeNull()
    expect(adminPageFromLink(at('/administrator'), storage())).toBeNull()
  })

  it('goes back to the section where a Keycloak sign-in started, once', () => {
    const kept = storage()
    returnToAdminAfterSignIn({ pathname: '/admin.html', hash: '#jurnal' }, kept)
    expect(adminPageFromLink(at('/'), kept)).toBe('/admin.html#jurnal')
    reachedAdmin(kept)
    expect(adminPageFromLink(at('/'), kept)).toBeNull()
  })

  it('does not remember a sign-in on Taskel’s own page', () => {
    const kept = storage()
    returnToAdminAfterSignIn({ pathname: '/', hash: '' }, kept)
    expect(adminPageFromLink(at('/'), kept)).toBeNull()
  })
})
