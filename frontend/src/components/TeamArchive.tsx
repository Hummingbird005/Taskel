import { useEffect, useState } from 'react'
import { attachmentsApi } from '../api/attachments'
import { ApiError } from '../api/client'
import { teamApi, type ArchivePerson } from '../api/team'
import type { TaskItem } from '../api/tasks'
import Icon from './Icon'
import TaskDetail from './TaskDetail'
import TaskRow from './TaskRow'
import Button from './ui/Button'
import EmptyState from './ui/EmptyState'
import { TaskListSkeleton } from './ui/Skeleton'

interface Props {
  department: string
  today: string
  onSessionExpired: () => void
}

interface Page {
  /** The person and search the page is for. */
  key: string
  tasks: TaskItem[]
  next: string | null
  loading: boolean
  failed: boolean
}


/** Who answers for a task, whose files the manager reads through the team view. */
const responsibleOf = (task: TaskItem) => task.assignee?.id ?? task.createdBy.id

/**
 * Everything completed in the department, newest first, also by people who have since moved to another
 * department: for looking back, for reading only.
 */
export default function TeamArchive({ department, today, onSessionExpired }: Props) {
  const [people, setPeople] = useState<ArchivePerson[]>([])
  const [person, setPerson] = useState('')
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const key = `${person}|${query}`
  const [loaded, setPage] = useState<Page | null>(null)
  // Until the page for the current filters arrives, the list shows it is loading.
  const page: Page = loaded?.key === key ? loaded : { key, tasks: [], next: null, loading: true, failed: false }
  const [opened, setOpened] = useState<TaskItem | null>(null)

  useEffect(() => {
    let cancelled = false
    teamApi
      .archivePeople(department)
      .then((loaded) => !cancelled && setPeople(loaded))
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
      })
    return () => {
      cancelled = true
    }
  }, [department, onSessionExpired])

  // The search runs after a pause in typing.
  useEffect(() => {
    const timer = setTimeout(() => setQuery(search.trim()), 300)
    return () => clearTimeout(timer)
  }, [search])

  useEffect(() => {
    let cancelled = false
    const forKey = `${person}|${query}`
    teamApi
      .archive(department, { person: person || null, search: query })
      .then((first) => !cancelled && setPage({ key: forKey, tasks: first.tasks, next: first.next, loading: false, failed: false }))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setPage({ key: forKey, tasks: [], next: null, loading: false, failed: true })
      })
    return () => {
      cancelled = true
    }
  }, [department, person, query, onSessionExpired])

  function loadMore() {
    const before = page.next
    if (!before) return
    setPage({ ...page, loading: true })
    teamApi
      .archive(department, { person: person || null, search: query, before })
      .then((more) =>
        setPage((p) => {
          if (!p || p.key !== page.key) return p
          // Pages meet at the same moment; a task on both is shown once.
          const seen = new Set(p.tasks.map((t) => t.id))
          return { ...p, tasks: [...p.tasks, ...more.tasks.filter((t) => !seen.has(t.id))], next: more.next, loading: false, failed: false }
        }),
      )
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setPage((p) => (p && p.key === page.key ? { ...p, loading: false, failed: true } : p))
      })
  }

  const members = people.filter((p) => p.isMember)
  const former = people.filter((p) => !p.isMember)
  const filtered = person !== '' || query !== ''

  return (
    <div className="team-archive">
      <div className="team-archive-filters">
        <label className="team-department">
          <span>Persoană</span>
          <select value={person} onChange={(e) => setPerson(e.target.value)} aria-label="Persoană">
            <option value="">Toată lumea</option>
            {members.length > 0 && (
              <optgroup label="În departament">
                {members.map((p) => (
                  <option key={p.user.id} value={p.user.id}>
                    {p.user.displayName}
                  </option>
                ))}
              </optgroup>
            )}
            {former.length > 0 && (
              <optgroup label="Au plecat din departament">
                {former.map((p) => (
                  <option key={p.user.id} value={p.user.id}>
                    {p.user.hasLeft
                      ? p.user.displayName
                      : `${p.user.displayName} (${p.department ? `acum în ${p.department}` : 'fără departament'})`}
                  </option>
                ))}
              </optgroup>
            )}
          </select>
        </label>
        <label className="search team-archive-search">
          <Icon name="search" size={15} />
          <input
            type="search"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Caută în titlu și mesaj"
            aria-label="Caută în arhivă"
            maxLength={200}
          />
        </label>
      </div>

      {page.loading && page.tasks.length === 0 ? (
        <TaskListSkeleton rows={4} />
      ) : page.failed && page.tasks.length === 0 ? (
        <EmptyState error title="Arhiva nu a putut fi încărcată">
          Încearcă din nou peste câteva momente.
        </EmptyState>
      ) : page.tasks.length === 0 ? (
        <EmptyState icon="inbox" title={filtered ? 'Niciun task găsit' : 'Arhiva e goală'}>
          {filtered
            ? 'Niciun task finalizat în departament nu se potrivește.'
            : 'Aici apar task-urile finalizate în departament, și după ce cei care le-au rezolvat se mută în altul.'}
        </EmptyState>
      ) : (
        <>
          <ul className="task-list">
            {page.tasks.map((task) => (
              <TaskRow key={task.id} task={task} today={today} onOpen={() => setOpened(task)} showHolder />
            ))}
          </ul>
          {page.next ? (
            <div className="archive-more">
              <Button onClick={loadMore} disabled={page.loading}>
                {page.loading ? 'Se încarcă…' : 'Încarcă mai multe'}
              </Button>
            </div>
          ) : (
            <p className="archive-end">{filtered ? 'Nu mai sunt task-uri care să se potrivească.' : 'Acestea sunt toate task-urile finalizate.'}</p>
          )}
          {page.failed && (
            <p className="error" role="alert">
              Nu am putut încărca restul arhivei.
            </p>
          )}
        </>
      )}

      {opened && (
        <TaskDetail
          task={opened}
          today={today}
          attachmentUrl={(file) => attachmentsApi.memberDownloadUrl(responsibleOf(opened), opened.id, file.id)}
          onClose={() => setOpened(null)}
        />
      )}
    </div>
  )
}
