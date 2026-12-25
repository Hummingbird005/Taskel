import { useEffect, useState } from 'react'
import { adminApi, type AdminProject } from '../api/admin'
import { ApiError } from '../api/client'
import Icon from '../components/Icon'
import TargetPicker from '../components/TargetPicker'
import Banner from '../components/ui/Banner'
import Button from '../components/ui/Button'
import DataTable from '../components/ui/DataTable'
import EmptyState from '../components/ui/EmptyState'
import { TableSkeleton } from '../components/ui/Skeleton'
import { formatDueDate, formatRange } from '../lib/dates'
import { fold } from '../lib/people'
import { countLabel } from '../lib/text'

/** From how many projects on searching is worth a field of its own. */
const SEARCH_FROM = 8

function period(project: AdminProject): string {
  const { startDate, endDate } = project
  if (startDate && endDate) return formatRange(startDate, endDate)
  if (endDate) return `până la ${formatDueDate(endDate)}`
  return startDate ? `din ${formatDueDate(startDate)}` : 'Fără perioadă'
}

/** Every project and who answers for it. Its tasks stay with its people; only the lead can be changed here. */
export default function AdminProjects({ onSessionExpired }: { onSessionExpired: () => void }) {
  const [projects, setProjects] = useState<AdminProject[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  /** The project whose lead is being changed, and who was picked so far. */
  const [editing, setEditing] = useState<{ id: string; person: string } | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    let cancelled = false
    adminApi
      .projects()
      .then((loaded) => !cancelled && setProjects(loaded))
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca proiectele.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  async function save(project: AdminProject, leadId: string) {
    setSaving(true)
    setError(null)
    setDone(null)
    try {
      const saved = await adminApi.changeLead(project.id, leadId)
      setProjects((prev) => prev?.map((p) => (p.id === saved.id ? saved : p)) ?? null)
      setEditing(null)
      setDone(`${saved.lead?.displayName} e acum responsabilul proiectului „${saved.name}”.`)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(`Nu am putut schimba responsabilul proiectului „${project.name}”. Încearcă din nou.`)
    } finally {
      setSaving(false)
    }
  }

  if (!projects) {
    return error ? (
      <EmptyState error title="Proiectele nu au putut fi încărcate">
        {error}
      </EmptyState>
    ) : (
      <TableSkeleton />
    )
  }

  const needle = fold(search.trim())
  const shown = projects.filter((p) => !needle || fold(`${p.name} ${p.lead?.displayName ?? ''}`).includes(needle))
  return (
    <div className="team">
      <div className="team-head">
        <div>
          <h2>Toate proiectele</h2>
          <p className="muted">
            Poți schimba responsabilul, de exemplu când a plecat. Oamenii, task-urile și perioada se schimbă de
            către responsabil, în Taskel; cine a condus proiectul până acum rămâne membru.
          </p>
        </div>
        {projects.length >= SEARCH_FROM && (
          <label className="search">
            <Icon name="search" />
            <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Caută un proiect" aria-label="Caută un proiect" />
          </label>
        )}
      </div>
      {error && <Banner onClose={() => setError(null)}>{error}</Banner>}
      {done && <Banner tone="info" onClose={() => setDone(null)}>{done}</Banner>}

      {shown.length === 0 ? (
        <EmptyState icon="folder" title={projects.length === 0 ? 'Niciun proiect încă' : 'Niciun proiect nu se potrivește'}>
          {projects.length === 0 ? 'Proiectele le creează managerii și cei cu bifa Proiecte, în Taskel.' : 'Caută după numele proiectului sau al responsabilului.'}
        </EmptyState>
      ) : (
        <DataTable label="Proiecte">
          <thead>
            <tr>
              <th scope="col">Proiect</th>
              <th scope="col">Stare</th>
              <th scope="col">Oameni</th>
              <th scope="col">Responsabil</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((project) => (
              <tr key={project.id}>
                <th scope="row">
                  <span className="member-name">
                    {project.name}
                    <small className="muted">
                      {period(project)}
                      {project.createdBy && ` · creat de ${project.createdBy.displayName}`}
                    </small>
                  </span>
                </th>
                <td data-label="Stare">
                  <span className="chip">{project.status === 'active' ? 'Activ' : 'Încheiat'}</span>
                </td>
                <td data-label="Oameni">
                  {countLabel(project.memberCount, 'membru', 'membri')}
                  {project.groupCount > 0 && `, ${countLabel(project.groupCount, 'grup', 'grupuri')}`}
                </td>
                <td data-label="Responsabil">
                  {editing?.id === project.id ? (
                    <form
                      className="lead-form"
                      onSubmit={(e) => {
                        e.preventDefault()
                        if (editing.person && !saving) void save(project, editing.person)
                      }}
                    >
                      <TargetPicker
                        groups={[]}
                        exclude={project.lead ? [project.lead.id] : undefined}
                        value={editing.person}
                        onChange={(person) => setEditing({ id: project.id, person })}
                        label={`Responsabil nou: ${project.name}`}
                        placeholder="Caută o persoană"
                        autoFocus
                      />
                      <Button type="submit" variant="primary" small loading={saving} disabled={!editing.person}>
                        Salvează
                      </Button>
                      <Button small disabled={saving} onClick={() => setEditing(null)}>
                        Renunță
                      </Button>
                    </form>
                  ) : (
                    <span className="account-state">
                      {project.lead ? project.lead.displayName : <span className="chip danger">Fără responsabil</span>}
                      <Button small onClick={() => setEditing({ id: project.id, person: '' })} aria-label={`Schimbă responsabilul: ${project.name}`}>
                        {project.lead ? 'Schimbă' : 'Alege'}
                      </Button>
                    </span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </DataTable>
      )}
    </div>
  )
}
