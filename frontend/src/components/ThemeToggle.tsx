import { useEffect, useState } from 'react'
import { isDark, loadTheme, onThemeChange, saveTheme, toggledTheme, type Theme } from '../lib/theme'
import Icon from './Icon'

/**
 * A small switch in the corner: the same theme in the other light (Soft and Soft Noapte, Luminoasă and
 * Întunecată, Frost and Amber). The full list of themes stays in the sidebar's picker.
 */
export default function ThemeToggle({ className = '' }: { className?: string }) {
  const [theme, setTheme] = useState<Theme>(loadTheme)
  useEffect(() => onThemeChange(setTheme), [])
  const dark = isDark(theme)

  return (
    <button
      type="button"
      role="switch"
      aria-checked={dark}
      className={`theme-toggle${dark ? ' is-dark' : ''} ${className}`.trim()}
      onClick={() => saveTheme(toggledTheme(theme))}
      title={dark ? 'Treci pe varianta luminoasă' : 'Treci pe varianta întunecată'}
      aria-label="Temă întunecată"
    >
      <span className="theme-toggle-knob" aria-hidden="true">
        <Icon name={dark ? 'moon' : 'sun'} size={14} />
      </span>
    </button>
  )
}
