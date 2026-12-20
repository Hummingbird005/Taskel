/** A look the user picked. `system` follows the device: light or dark. */
export type Theme = 'system' | 'light' | 'dark' | 'frost' | 'amber' | 'soft' | 'soft-dark'

export const THEMES: { id: Theme; label: string }[] = [
  { id: 'system', label: 'Automată' },
  { id: 'light', label: 'Luminoasă' },
  { id: 'dark', label: 'Întunecată' },
  { id: 'soft', label: 'Soft' },
  { id: 'soft-dark', label: 'Soft Noapte' },
  { id: 'frost', label: 'Arctic Frost' },
  { id: 'amber', label: 'Amber Glass' },
]

/** Themes whose surfaces are translucent glass over blurred shapes. Keep in step with index.html. */
const GLASS_THEMES: Theme[] = ['frost', 'amber']
/** Themes whose surfaces are pressed out of, and into, one soft material. Keep in step with index.html. */
const SOFT_THEMES: Theme[] = ['soft', 'soft-dark']

/** Each theme's counterpart for the light and dark switch. */
const COUNTERPART: Record<Theme, Theme> = {
  system: 'dark',
  light: 'dark',
  dark: 'light',
  soft: 'soft-dark',
  'soft-dark': 'soft',
  frost: 'amber',
  amber: 'frost',
}
const DARK_THEMES: Theme[] = ['dark', 'soft-dark', 'amber']

/** What a browser that has never picked a theme gets. Keep in step with index.html. */
export const DEFAULT_THEME: Theme = 'soft'

const KEY = 'taskel.theme'
const isTheme = (value: unknown): value is Theme => THEMES.some((theme) => theme.id === value)

/** The saved choice. It is kept in this browser, so it also applies to the sign-in screen. */
export function loadTheme(): Theme {
  try {
    const saved = localStorage.getItem(KEY)
    return isTheme(saved) ? saved : DEFAULT_THEME
  } catch {
    // Storage can be blocked; the app then shows the default.
    return DEFAULT_THEME
  }
}

/** Whether a theme looks dark; for `system`, whether the device asks for dark. */
export function isDark(theme: Theme): boolean {
  if (theme === 'system') return typeof matchMedia === 'function' && matchMedia('(prefers-color-scheme: dark)').matches
  return DARK_THEMES.includes(theme)
}

/** The same theme in the other light: Soft and Soft Noapte, Luminoasă and Întunecată, Frost and Amber. */
export function toggledTheme(theme: Theme): Theme {
  if (theme === 'system') return isDark('system') ? 'light' : 'dark'
  return COUNTERPART[theme]
}

/** Applies a theme to the page. `index.html` does the same before the first paint, to avoid a flash. */
export function applyTheme(theme: Theme) {
  const root = document.documentElement
  if (theme === 'system') delete root.dataset.theme
  else root.dataset.theme = theme
  // The glass themes share their structure, which the stylesheet keys on this attribute.
  if (GLASS_THEMES.includes(theme)) root.dataset.glass = ''
  else delete root.dataset.glass
  // So do the soft themes.
  if (SOFT_THEMES.includes(theme)) root.dataset.soft = ''
  else delete root.dataset.soft
}

/** Tells every part of the page that shows the theme (the picker, the switch) that it changed. */
const CHANGED = 'taskel:theme'

export function saveTheme(theme: Theme) {
  applyTheme(theme)
  try {
    // Every choice is saved, `system` too: without one the default applies.
    if (theme === DEFAULT_THEME) localStorage.removeItem(KEY)
    else localStorage.setItem(KEY, theme)
  } catch {
    // Not saved: the choice still holds until the page is closed.
  }
  window.dispatchEvent(new CustomEvent<Theme>(CHANGED, { detail: theme }))
}

/** Calls `listener` whenever the theme is changed elsewhere on the page. Returns the way to stop. */
export function onThemeChange(listener: (theme: Theme) => void): () => void {
  const handle = (e: Event) => listener((e as CustomEvent<Theme>).detail)
  window.addEventListener(CHANGED, handle)
  return () => window.removeEventListener(CHANGED, handle)
}
