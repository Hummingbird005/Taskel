import { useEffect, useState } from 'react'
import { auditApi, type AuditChange, type AuditEntry, type AuditFilter, type AuditOptions } from '../api/audit'
import { ApiError } from '../api/client'
import { formatDateTime } from '../lib/dates'
import { countLabel } from '../lib/text'
import Icon from '../components/Icon'
import Button from '../components/ui/Button'
import DataTable from '../components/ui/DataTable'
import EmptyState from '../components/ui/EmptyState'
import { TableSkeleton } from '../components/ui/Skeleton'

interface Props {
  today: string
  onSessionExpired: () => void
}

interface Page {
  /** The filter the page is for. */
  key: string
  entries: AuditEntry[]
  next: number | null
  total: number
  loading: boolean
  failed: boolean
}

const NO_FILTER: AuditFilter = { person: '', action: '', result: '', from: '', to: '', search: '' }

/** Up to this many changes are shown at once; more are folded. */
const SHOWN_CHANGES = 3

/** The browser gives a half-typed year ("0002-01-01"); it is not a day anyone looks for yet. */
const day = (value: string) => (value >= '2000' ? value : '')

/** Who did what in Taskel, for administrators: filtered, read and exported, never changed. */
export default function AuditLog({ today, onSessionExpired }: Props) {
  const [options, setOptions] = useState<AuditOptions | null>(null)
  const [filter, setFilter] = useState<AuditFilter>(NO_FILTER)
  const [search, setSearch] = useState('')
  const [refresh, setRefresh] = useState(0)
  const [exporting, setExporting] = useState<'xlsx' | 'csv' | null>(null)
  const [exportError, setExportError] = useState<string | null>(null)
  const [loaded, setPage] = useState<Page | null>(null)
  const applied = { ...filter, from: day(filter.from), to: day(filter.to) }
  const appliedJson = JSON.stringify(applied)
  const key = `${refresh}|${appliedJson}`
  const page = loaded?.key === key ? loaded : null
  const reversed = applied.from !== '' && applied.to !== '' && applied.from > applied.to
  const filtered = appliedJson !== JSON.stringify(NO_FILTER)

  useEffect(() => {
    let cancelled = false
    auditApi
      .options()
      .then((found) => !cancelled && setOptions(found))
      .catch((err) => {
        if (!cancelled && err instanceof ApiError && err.status === 401) onSessionExpired()
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  // The search runs after a pause in typing.
  useEffect(() => {
    const timer = setTimeout(() => setFilter((f) => (f.search === search.trim() ? f : { ...f, search: search.trim() })), 300)
    return () => clearTimeout(timer)
  }, [search])

  useEffect(() => {
    if (reversed) return
    let cancelled = false
    auditApi
      .list(JSON.parse(appliedJson) as AuditFilter)
      .then((first) => {
        if (!cancelled) setPage({ key, entries: first.entries, next: first.next, total: first.total ?? 0, loading: false, failed: false })
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setPage({ key, entries: [], next: null, total: 0, loading: false, failed: true })
      })
    return () => {
      cancelled = true
    }
  }, [key, appliedJson, reversed, onSessionExpired])

  function change(part: Partial<AuditFilter>) {
    setExportError(null)
    setFilter((f) => ({ ...f, ...part }))
  }

  function loadMore() {
    if (!page?.next) return
    setPage({ ...page, loading: true, failed: false })
    auditApi
      .list(applied, page.next)
      .then((more) =>
        setPage((p) => (p?.key === page.key ? { ...p, entries: [...p.entries, ...more.entries], next: more.next, loading: false } : p)),
      )
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setPage((p) => (p?.key === page.key ? { ...p, loading: false, failed: true } : p))
      })
  }

  async function exportAs(format: 'xlsx' | 'csv') {
    setExporting(format)
    setExportError(null)
    try {
      await auditApi.export(applied, format)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 400)
        setExportError('Sunt prea multe înregistrări pentru un singur fișier. Alege o perioadă mai scurtă.')
      else setExportError('Nu am putut exporta jurnalul. Încearcă din nou.')
    } finally {
      setExporting(null)
    }
  }

  return (
    <div className="team audit-log">
      <div className="team-head">
        <div>
          <h2>Jurnalul de audit</h2>
          <p className="muted">
            Cine s-a conectat, ce s-a schimbat și ce fișiere s-au descărcat. Înregistrările nu se pot modifica sau șterge de aici; cât se păstrează alegi în Setări sistem.
          </p>
        </div>
        <div className="audit-actions">
          <Button onClick={() => setRefresh((n) => n + 1)}>Reîncarcă</Button>
          {(['xlsx', 'csv'] as const).map((format) => (
            <Button key={format} onClick={() => exportAs(format)} loading={exporting === format}
              disabled={reversed || exporting !== null || !page || page.entries.length === 0}>
              <Icon name="download" size={15} /> {format === 'xlsx' ? 'Excel' : 'CSV'}
            </Button>
          ))}
        </div>
      </div>

      <div className="audit-filters" role="search" aria-label="Filtrele jurnalului">
        <label className="field">
          <span>Persoană</span>
          <select value={filter.person} onChange={(e) => change({ person: e.target.value })}>
            <option value="">Toată lumea</option>
            {options?.people.map((p) => (
              <option key={p.id} value={p.id}>
                {p.displayName}
                {p.hasLeft ? ' (plecat)' : ''}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>Acțiune</span>
          <select value={filter.action} onChange={(e) => change({ action: e.target.value })}>
            <option value="">Toate acțiunile</option>
            {options?.actions.map((g) => (
              <optgroup key={g.group} label={g.group}>
                {g.actions.map((a) => (
                  <option key={a.action} value={a.action}>
                    {a.text}
                  </option>
                ))}
              </optgroup>
            ))}
          </select>
        </label>
        <label className="field">
          <span>Rezultat</span>
          <select value={filter.result} onChange={(e) => change({ result: e.target.value as AuditFilter['result'] })}>
            <option value="">Oricare</option>
            <option value="succeeded">Reușite</option>
            <option value="unsuccessful">Eșuate sau refuzate</option>
          </select>
        </label>
        <label className="field">
          <span>De la</span>
          <input type="date" value={filter.from} max={today} onChange={(e) => change({ from: e.target.value })} />
        </label>
        <label className="field">
          <span>Până la</span>
          <input type="date" value={filter.to} max={today} onChange={(e) => change({ to: e.target.value })} />
        </label>
        <label className="field audit-search">
          <span>Căutare</span>
          <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Nume, fișier, proiect, valoare sau adresă IP" maxLength={200} />
        </label>
        {(filtered || search !== '') && (
          <Button
            onClick={() => {
              setSearch('')
              change(NO_FILTER)
            }}
          >
            Șterge filtrele
          </Button>
        )}
      </div>

      {exportError && (
        <p className="error" role="alert">
          {exportError}
        </p>
      )}

      {reversed ? (
        <EmptyState icon="calendar" title="Perioada e inversată">
          „De la” trebuie să fie înainte de „Până la”.
        </EmptyState>
      ) : !page ? (
        <TableSkeleton />
      ) : page.failed && page.entries.length === 0 ? (
        <EmptyState error title="Jurnalul nu a putut fi încărcat">
          Încearcă din nou peste câteva momente.
        </EmptyState>
      ) : page.entries.length === 0 ? (
        <EmptyState icon="search" title={filtered ? 'Nicio înregistrare găsită' : 'Jurnalul e gol'}>
          {filtered ? 'Nimic nu se potrivește cu filtrele alese.' : 'Aici apar conectările și schimbările făcute de acum înainte.'}
        </EmptyState>
      ) : (
        <>
          <output className="muted audit-total">{countLabel(page.total, 'înregistrare', 'înregistrări')}</output>
          <DataTable label="Jurnalul de audit">
            <thead>
              <tr>
                <th scope="col">Când</th>
                <th scope="col">Persoană</th>
                <th scope="col">Acțiune</th>
                <th scope="col">Detalii</th>
                <th scope="col">Adresă IP</th>
              </tr>
            </thead>
            <tbody>
              {page.entries.map((entry) => (
                <Row key={entry.id} entry={entry} />
              ))}
            </tbody>
          </DataTable>
          {page.failed && (
            <p className="error" role="alert">
              Nu am putut încărca restul jurnalului.
            </p>
          )}
          {page.next && (
            <div className="archive-more">
              <Button onClick={loadMore} loading={page.loading}>
                Încarcă mai multe
              </Button>
            </div>
          )}
        </>
      )}
    </div>
  )
}

function Row({ entry }: { entry: AuditEntry }) {
  // A person acting on their own account is named once.
  const target = entry.target === entry.actorName ? null : entry.target
  const { changes } = entry
  const how = [entry.reason, entry.via].filter(Boolean).join(' · ')
  return (
    <tr>
      <td data-label="Când">
        <time dateTime={entry.at}>{formatDateTime(entry.at)}</time>
      </td>
      <th scope="row" className="audit-wrap">
        {entry.actor === 'person' ? <Named text={entry.actorName} /> : <span className="muted">{entry.actorName}</span>}
      </th>
      <td data-label="Acțiune" className="audit-what">
        <span className="audit-action">
          {entry.actionText}
          {entry.result !== 'succeeded' && <span className={`chip audit-${entry.result}`}>{entry.resultText}</span>}
        </span>
      </td>
      <td data-label="Detalii" className="audit-wrap">
        <div className="audit-details">
          {target && <Named text={target} />}
          {how && <span className="muted">{how}</span>}
          {changes.length > SHOWN_CHANGES ? (
            <details>
              <summary>{countLabel(changes.length, 'valoare', 'valori')}</summary>
              <Changes changes={changes} />
            </details>
          ) : (
            changes.length > 0 && <Changes changes={changes} />
          )}
          {!target && !how && changes.length === 0 && '—'}
        </div>
      </td>
      <td data-label="Adresă IP">{entry.ipAddress ?? '—'}</td>
    </tr>
  )
}

/** "Ana Pop (ana@firma.ro)", as the log keeps people, with the address under the name. */
function Named({ text }: { text: string }) {
  const parts = /^(.+) \((\S+@\S+)\)$/.exec(text)
  if (!parts) return <span>{text}</span>
  return (
    <span className="member-name">
      {parts[1]}
      <small className="muted">{parts[2]}</small>
    </span>
  )
}

function Changes({ changes }: { changes: AuditChange[] }) {
  return (
    <ul className="audit-changes">
      {changes.map((c) => (
        <li key={c.label}>
          <span className="muted">{c.label}: </span>
          {c.secret ?? (
            <>
              {c.from !== null && (
                <>
                  <del>{c.from}</del>
                  <span aria-hidden="true"> → </span>
                </>
              )}
              {c.to ?? <span className="muted">gol</span>}
            </>
          )}
        </li>
      ))}
    </ul>
  )
}
