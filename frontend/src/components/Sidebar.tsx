import { useState, type ReactNode } from 'react'
import type { User } from '../api/auth'
import {
  loadCollapsed,
  PROJECT_LIMITS,
  saveCollapsed,
  TAG_LIMITS,
  visibleItems,
  type ListItem,
  type ListLimits,
  type SectionKey,
} from '../lib/sidebarLists'
import type { ProjectCount, TagCount, View } from '../lib/taskViews'
import Icon, { type IconName } from './Icon'
import ThemePicker from './ThemePicker'

export interface ViewCounts {
  all: number
  today: number
  upcoming: number
  overdue: number
  delegated: number
  claimable: number
  forwarded: number
}

interface Props {
  user: User
  view: View
  counts: ViewCounts
  tags: TagCount[]
  /** The active projects the user is in, with their own open tasks in each. */
  projects?: ProjectCount[]
  onSelect: (view: View) => void
  onLogout: () => void
}

/** A key for a view, telling apart the views of different tags and projects. */
const viewKey = (v: View) => (v.kind === 'tag' ? `tag:${v.tag}` : v.kind === 'project' ? `project:${v.id}` : v.kind)

export default function Sidebar({ user, view, counts, tags, projects = [], onSelect, onLogout }: Props) {
  const activeTag = view.kind === 'tag' ? view.tag : undefined
  const activeProject = view.kind === 'project' ? view.id : undefined

  function item(target: View, icon: IconName, label: string, count = 0, tone?: 'danger') {
    const active = viewKey(view) === viewKey(target)
    return (
      <li key={viewKey(target)}>
        <button
          type="button"
          className={`nav-item${active ? ' active' : ''}`}
          aria-current={active ? 'page' : undefined}
          onClick={() => onSelect(target)}
        >
          <Icon name={icon} />
          <span className="nav-label">{label}</span>
          {count > 0 && <span className={tone ? `nav-count ${tone}` : 'nav-count'}>{count}</span>}
        </button>
      </li>
    )
  }

  return (
    <nav className="sidebar" aria-label="Vederi">
      <div className="sidebar-brand">
        <span className="brand-mark" aria-hidden="true">
          ✓
        </span>
        <span>Taskel</span>
      </div>

      <div className="sidebar-scroll">
        <ul className="nav-list">
          {item({ kind: 'dashboard' }, 'home', 'Acasă')}
          {item({ kind: 'all' }, 'inbox', 'Toate task-urile', counts.all)}
          {item({ kind: 'today' }, 'sun', 'Azi', counts.today)}
          {item({ kind: 'upcoming' }, 'calendar', 'Urmează', counts.upcoming)}
          {item({ kind: 'overdue' }, 'alert', 'Întârziate', counts.overdue, 'danger')}
          {item({ kind: 'completed' }, 'checkCircle', 'Finalizate')}
          {item({ kind: 'claimable' }, 'hand', 'De preluat', counts.claimable)}
          {item({ kind: 'delegated' }, 'send', 'Delegate', counts.delegated)}
          {item({ kind: 'forwarded' }, 'forward', 'Direcționate', counts.forwarded)}
        </ul>

        <NavSection
          title="Proiecte"
          id="nav-projects"
          storageKey="taskel.navProjectsCollapsed"
          limits={PROJECT_LIMITS}
          items={projects.map((p) => ({ ...p, key: p.id, label: p.name }))}
          active={activeProject}
          lead={item({ kind: 'projects' }, 'board', 'Toate proiectele')}
          renderItem={({ id, name, open }) => item({ kind: 'project', id, name }, 'folder', name, open)}
          words={{ all: 'proiectele', one: 'Încă un proiect', many: (n) => `Încă ${n} proiecte`, search: 'Caută un proiect', none: 'Niciun proiect nu se potrivește.' }}
        />

        <NavSection
          title="Etichete"
          id="nav-tags"
          storageKey="taskel.navTagsCollapsed"
          limits={TAG_LIMITS}
          items={tags.map((t) => ({ ...t, key: t.tag, label: t.tag }))}
          active={activeTag}
          empty="Etichetele pe care le pui pe task-uri apar aici."
          renderItem={({ tag, open }) => item({ kind: 'tag', tag }, 'hash', tag, open)}
          words={{
            all: 'etichetele',
            one: 'Încă o etichetă',
            many: (n) => `Încă ${n} etichete`,
            search: 'Caută o etichetă',
            none: 'Nicio etichetă nu se potrivește.',
          }}
        />

        {user.role !== 'user' && (
          <>
            <h2 className="nav-heading">Organizare</h2>
            <ul className="nav-list">
              {item({ kind: 'team' }, 'users', 'Echipă')}
              {item({ kind: 'teamTasks' }, 'calendar', 'Task-urile echipei')}
              {item({ kind: 'groups' }, 'hand', 'Grupuri')}
              {user.role === 'admin' && item({ kind: 'admin' }, 'shield', 'Utilizatori')}
              {user.role === 'admin' && item({ kind: 'settings' }, 'settings', 'Setări sistem')}
              {user.role === 'admin' && item({ kind: 'audit' }, 'clock', 'Jurnal')}
            </ul>
          </>
        )}

        <h2 className="nav-heading">Contul meu</h2>
        <ul className="nav-list">
          {item({ kind: 'absence' }, 'umbrella', 'Concediu')}
          {item({ kind: 'integrations' }, 'plug', 'Integrări')}
        </ul>
      </div>

      <ThemePicker />
      <div className="sidebar-user">
        <span className="avatar" aria-hidden="true">
          {user.displayName.charAt(0).toUpperCase()}
        </span>
        <span className="sidebar-email" title={user.email}>
          {user.displayName}
          {user.department && <small>{user.department}</small>}
        </span>
        <button type="button" className="sidebar-icon-button" onClick={onLogout} aria-label="Deconectare" title="Deconectare">
          <Icon name="logout" />
        </button>
      </div>
    </nav>
  )
}

interface NavSectionProps<T extends ListItem> {
  title: string
  /** The id of the list, for the heading's aria-controls. */
  id: string
  storageKey: SectionKey
  limits: ListLimits
  items: T[]
  /** The key of the open item: listed even when the section is folded or the item is not among the busiest. */
  active?: string
  /** An entry always listed first, folded or not (the projects' "Toate proiectele"). */
  lead?: ReactNode
  /** Shown in place of the list when there are no items. */
  empty?: string
  renderItem: (item: T) => ReactNode
  /** The section's words: "proiectele" for the heading's tooltip, "Încă un proiect", and so on. */
  words: { all: string; one: string; many: (n: number) => string; search: string; none: string }
}

/**
 * A sidebar section with a list that can grow long: its heading folds it (remembered between visits), past
 * {@link ListLimits.shown} items only the busiest are listed until "Încă …" shows the rest, and past
 * {@link ListLimits.searchFrom} the full list gets a search field.
 */
function NavSection<T extends ListItem>({ title, id, storageKey, limits, items, active, lead, empty, renderItem, words }: NavSectionProps<T>) {
  const [collapsed, setCollapsed] = useState(() => loadCollapsed(storageKey))
  const [expanded, setExpanded] = useState(false)
  const [query, setQuery] = useState('')
  const { shown, hidden } = visibleItems(items, limits, { expanded, query, active })
  // Folded, the section still shows the open item, so the current view stays visible in the menu.
  const listed = collapsed ? items.filter((i) => i.key === active) : shown

  function toggleSection() {
    const next = !collapsed
    setCollapsed(next)
    saveCollapsed(storageKey, next)
  }

  function toggleExpanded() {
    setExpanded(!expanded)
    setQuery('')
  }

  return (
    <>
      <h2 className="nav-heading">
        {items.length === 0 ? (
          title
        ) : (
          <button
            type="button"
            className="nav-heading-toggle"
            aria-expanded={!collapsed}
            aria-controls={id}
            title={collapsed ? `Arată ${words.all}` : `Ascunde ${words.all}`}
            onClick={toggleSection}
          >
            <span>{title}</span>
            <span className="nav-heading-count">{items.length}</span>
            <Icon name={collapsed ? 'chevronRight' : 'chevronDown'} size={14} />
          </button>
        )}
      </h2>
      {items.length === 0 && !lead ? (
        <p className="nav-empty">{empty}</p>
      ) : (
        <div id={id}>
          {lead && <ul className="nav-list">{lead}</ul>}
          {!collapsed && expanded && items.length > limits.searchFrom && (
            <label className="search nav-search">
              <Icon name="search" />
              <input
                type="text"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Escape' && query) {
                    e.stopPropagation()
                    setQuery('')
                  }
                }}
                placeholder={words.search}
                aria-label={words.search}
              />
            </label>
          )}
          {listed.length > 0 && <ul className="nav-list">{listed.map(renderItem)}</ul>}
          {!collapsed && expanded && query.trim() !== '' && shown.length === 0 && <p className="nav-empty">{words.none}</p>}
          {!collapsed && (hidden > 0 || expanded) && (
            <button type="button" className="nav-more" aria-expanded={expanded} onClick={toggleExpanded}>
              <Icon name={expanded ? 'chevronUp' : 'chevronDown'} />
              <span className="nav-label">{expanded ? 'Mai puține' : hidden === 1 ? words.one : words.many(hidden)}</span>
            </button>
          )}
        </div>
      )}
    </>
  )
}
