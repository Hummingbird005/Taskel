import { useState } from 'react'
import type { User } from '../api/auth'
import { loadTagsCollapsed, saveTagsCollapsed, TAGS_SEARCH_FROM, visibleTags } from '../lib/sidebarTags'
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
  const [tagsCollapsed, setTagsCollapsed] = useState(loadTagsCollapsed)
  const [allTags, setAllTags] = useState(false)
  const [tagQuery, setTagQuery] = useState('')
  const activeTag = view.kind === 'tag' ? view.tag : undefined
  const { shown: shownTags, hidden: hiddenTags } = visibleTags(tags, { expanded: allTags, query: tagQuery, active: activeTag })
  // Folded, the section still shows the open tag, so the current view stays visible in the menu.
  const listedTags = tagsCollapsed ? tags.filter((t) => t.tag === activeTag) : shownTags

  function toggleTagsSection() {
    const next = !tagsCollapsed
    setTagsCollapsed(next)
    saveTagsCollapsed(next)
  }

  function toggleAllTags() {
    setAllTags(!allTags)
    setTagQuery('')
  }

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

        <h2 className="nav-heading">Proiecte</h2>
        <ul className="nav-list">
          {item({ kind: 'projects' }, 'board', 'Toate proiectele')}
          {projects.map(({ id, name, open }) => item({ kind: 'project', id, name }, 'folder', name, open))}
        </ul>

        <h2 className="nav-heading">
          {tags.length === 0 ? (
            'Etichete'
          ) : (
            <button
              type="button"
              className="nav-heading-toggle"
              aria-expanded={!tagsCollapsed}
              aria-controls="nav-tags"
              title={tagsCollapsed ? 'Arată etichetele' : 'Ascunde etichetele'}
              onClick={toggleTagsSection}
            >
              <span>Etichete</span>
              <span className="nav-heading-count">{tags.length}</span>
              <Icon name={tagsCollapsed ? 'chevronRight' : 'chevronDown'} size={14} />
            </button>
          )}
        </h2>
        {tags.length === 0 ? (
          <p className="nav-empty">Etichetele pe care le pui pe task-uri apar aici.</p>
        ) : (
          <div id="nav-tags">
            {!tagsCollapsed && allTags && tags.length > TAGS_SEARCH_FROM && (
              <label className="search nav-search">
                <Icon name="search" />
                <input
                  type="text"
                  value={tagQuery}
                  onChange={(e) => setTagQuery(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Escape' && tagQuery) {
                      e.stopPropagation()
                      setTagQuery('')
                    }
                  }}
                  placeholder="Caută o etichetă"
                  aria-label="Caută o etichetă"
                />
              </label>
            )}
            <ul className="nav-list">{listedTags.map(({ tag, open }) => item({ kind: 'tag', tag }, 'hash', tag, open))}</ul>
            {!tagsCollapsed && allTags && tagQuery.trim() !== '' && shownTags.length === 0 && (
              <p className="nav-empty">Nicio etichetă nu se potrivește.</p>
            )}
            {!tagsCollapsed && (hiddenTags > 0 || allTags) && (
              <button type="button" className="nav-more" aria-expanded={allTags} onClick={toggleAllTags}>
                <Icon name={allTags ? 'chevronUp' : 'chevronDown'} />
                <span className="nav-label">
                  {allTags ? 'Mai puține' : hiddenTags === 1 ? 'Încă o etichetă' : `Încă ${hiddenTags} etichete`}
                </span>
              </button>
            )}
          </div>
        )}

        {user.role !== 'user' && (
          <>
            <h2 className="nav-heading">Organizare</h2>
            <ul className="nav-list">
              {item({ kind: 'team' }, 'users', 'Echipă')}
              {item({ kind: 'teamTasks' }, 'calendar', 'Task-urile echipei')}
              {item({ kind: 'groups' }, 'hand', 'Grupuri')}
              {user.role === 'admin' && item({ kind: 'admin' }, 'shield', 'Utilizatori')}
              {user.role === 'admin' && item({ kind: 'settings' }, 'settings', 'Setări sistem')}
            </ul>
          </>
        )}

        <h2 className="nav-heading">Aplicații</h2>
        <ul className="nav-list">{item({ kind: 'integrations' }, 'plug', 'Integrări')}</ul>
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
