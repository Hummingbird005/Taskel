import DataTable from '../components/ui/DataTable'
import EmptyState from '../components/ui/EmptyState'
import { TableSkeleton } from '../components/ui/Skeleton'
import { useEffect, useState } from 'react'
import { adminApi, type AdminUser } from '../api/admin'
import type { User, UserRole } from '../api/auth'
import Button from '../components/ui/Button'
import { formatTimestamp } from '../lib/dates'
import { ApiError } from '../api/client'
import { validateDepartment } from '../lib/validation'

/** Why someone cannot be made an administrator, or stop being one, here; undefined when they can. */
function adminLockReason(account: AdminUser, isSelf: boolean): string | undefined {
  if (account.adminIsFixed) return 'Administrator stabilit în configurarea serverului'
  return isSelf ? 'Nu îți poți retrage singur dreptul de administrator' : undefined
}

/** Managers and administrators create projects without the Proiecte role. */
const impliesProjects = (account: AdminUser) => account.isAdmin || account.role === 'manager'

function accountKind(account: AdminUser): string {
  if (account.isKeycloakAccount) return 'Keycloak'
  return account.isDirectoryAccount ? 'Domeniu' : 'Local'
}

interface Props {
  user: User
  onSessionExpired: () => void
  /** Called after the signed-in user's own account changed, so the rest of the app can catch up. */
  onOwnAccountChanged: () => void
}

/** The administrator's screen: each account's role and department. */
export default function AdminUsers({ user, onSessionExpired, onOwnAccountChanged }: Props) {
  const [users, setUsers] = useState<AdminUser[] | null>(null)
  const [drafts, setDrafts] = useState<Record<string, string>>({})
  const [error, setError] = useState<string | null>(null)
  const [savedId, setSavedId] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    adminApi
      .users()
      .then((loaded) => {
        if (!cancelled) setUsers(loaded)
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else setError('Nu am putut încărca utilizatorii.')
      })
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  async function save(account: AdminUser, role: UserRole, department: string, rights: { canManageProjects?: boolean; isAdmin?: boolean } = {}) {
    const invalid = validateDepartment(department)
    if (invalid) {
      setError(invalid)
      return
    }
    // Another department is a move: the person loses what they had, and their open tasks wait for the old manager.
    const from = account.department?.trim()
    const to = department.trim()
    if (from && from.toLocaleLowerCase('ro') !== to.toLocaleLowerCase('ro')) {
      const where = to ? `în ${to}` : 'fără departament'
      const ok = window.confirm(
        `Muți ${account.displayName} din ${from} ${where}?\n\n` +
          `Nu va mai vedea task-urile pe care le are acum, nici pe cele finalizate. Cele deschise ajung la managerul din ${from}, ` +
          `în Echipă → De realocat. Ce a rezolvat rămâne în arhiva departamentului ${from}.`,
      )
      if (!ok) {
        setDrafts((prev) => {
          const next = { ...prev }
          delete next[account.id]
          return next
        })
        return
      }
    }
    try {
      const updated = await adminApi.updateUser(account.id, { role, department: department.trim() || null, ...rights })
      setUsers((prev) => prev?.map((u) => (u.id === updated.id ? updated : u)) ?? null)
      setDrafts((prev) => {
        const next = { ...prev }
        delete next[account.id]
        return next
      })
      setError(null)
      setSavedId(account.id)
      if (account.id === user.id) onOwnAccountChanged()
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else if (err instanceof ApiError && err.status === 403) setError('Doar administratorii pot modifica utilizatorii.')
      else setError(`Nu am putut salva modificarea pentru ${account.displayName}.`)
    }
  }

  function changeAdmin(account: AdminUser, department: string, isAdmin: boolean) {
    const question =
      `${account.displayName} devine administrator?\n\n` +
      'Va putea schimba setările serverului, conturile și drepturile tuturor și va vedea jurnalul.'
    if (isAdmin && !window.confirm(question)) return
    void save(account, account.role, department, { isAdmin })
  }

  /** Marks someone as having left the organization, or brings them back, after asking. */
  async function changeState(account: AdminUser, action: 'leave' | 'reactivate') {
    const question =
      action === 'leave'
        ? `${account.displayName} a plecat din organizație?\n\n` +
          'Nu se va mai putea conecta (nici cu parola, nici prin Active Directory sau Keycloak), tokenurile lui API se revocă ' +
          'și nu mai apare când alegi oameni. Task-urile lui deschise ajung la managerul departamentului, în Echipă → De realocat; ' +
          'ce a rezolvat rămâne în arhiva departamentului. Îl poți reactiva oricând.'
        : `Reactivezi contul lui ${account.displayName}?\n\nSe va putea conecta din nou. Task-urile de dinainte nu se întorc la el.`
    if (!window.confirm(question)) return
    try {
      const updated = action === 'leave' ? await adminApi.leave(account.id) : await adminApi.reactivate(account.id)
      setUsers((prev) => prev?.map((u) => (u.id === updated.id ? updated : u)) ?? null)
      setError(null)
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(`Nu am putut salva modificarea pentru ${account.displayName}.`)
    }
  }

  if (!users) {
    return error ? (
      <EmptyState error title="Utilizatorii nu au putut fi încărcați">
        {error}
      </EmptyState>
    ) : (
      <TableSkeleton />
    )
  }

  const departments = [...new Set(users.map((u) => u.department).filter((d): d is string => Boolean(d)))].sort((a, b) =>
    a.localeCompare(b, 'ro'),
  )

  return (
    <div className="team">
      <div className="team-head">
        <div>
          <h2>Roluri și departamente</h2>
          <p className="muted">
            Managerii văd încărcarea oamenilor din departamentul lor. Administratorii au în plus această pagină, oricare ar fi
            rolul lor. Modificările se salvează imediat.
          </p>
        </div>
      </div>

      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}

      <DataTable label="Utilizatori">
          <thead>
            <tr>
              <th scope="col">Utilizator</th>
              <th scope="col">Cont</th>
              <th scope="col">Rol</th>
              <th scope="col">Departament</th>
              <th scope="col">Stare</th>
            </tr>
          </thead>
          <tbody>
            {users.map((account) => {
              const isSelf = account.id === user.id
              const department = drafts[account.id] ?? account.department ?? ''
              return (
                <tr key={account.id} className={account.leftAt ? 'account-left' : undefined}>
                  <th scope="row">
                    <span className="member-name">
                      {account.displayName}
                      {account.displayName !== account.email && <small className="muted">{account.email}</small>}
                    </span>
                  </th>
                  <td data-label="Cont">{accountKind(account)}</td>
                  <td data-label="Rol">
                    <select
                      value={account.role}
                      disabled={Boolean(account.leftAt)}
                      onChange={(e) => save(account, e.target.value as UserRole, department)}
                      aria-label={`Rol: ${account.displayName}`}
                    >
                      <option value="user">Utilizator</option>
                      <option value="manager">Manager</option>
                    </select>
                    <label className="role-extra" title={adminLockReason(account, isSelf)}>
                      <input
                        type="checkbox"
                        checked={account.isAdmin}
                        disabled={isSelf || account.adminIsFixed || Boolean(account.leftAt)}
                        onChange={(e) => changeAdmin(account, department, e.target.checked)}
                      />
                      <span>Administrator</span>
                    </label>
                    <label
                      className="role-extra"
                      title={impliesProjects(account) ? 'Managerii și administratorii pot crea proiecte oricum' : 'Poate crea proiecte'}
                    >
                      <input
                        type="checkbox"
                        checked={impliesProjects(account) || account.canManageProjects}
                        disabled={impliesProjects(account) || Boolean(account.leftAt)}
                        onChange={(e) => save(account, account.role, department, { canManageProjects: e.target.checked })}
                      />
                      <span>Proiecte</span>
                    </label>
                  </td>
                  <td data-label="Departament">
                    <span className="department-cell">
                      <input
                        value={department}
                        list="departments"
                        maxLength={100}
                        placeholder="Fără departament"
                        disabled={Boolean(account.leftAt)}
                        onChange={(e) => {
                          setSavedId(null)
                          setDrafts((prev) => ({ ...prev, [account.id]: e.target.value }))
                        }}
                        onBlur={() => {
                          if (department.trim() !== (account.department ?? '')) save(account, account.role, department)
                        }}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') e.currentTarget.blur()
                        }}
                        aria-label={`Departament: ${account.displayName}`}
                      />
                      {savedId === account.id && (
                        <output className="saved">
                          Salvat
                        </output>
                      )}
                    </span>
                  </td>
                  <td data-label="Stare">
                    <span className="account-state">
                      {account.leftAt ? (
                        <>
                          <span className="chip">Plecat din {formatTimestamp(account.leftAt)}</span>
                          <Button small onClick={() => changeState(account, 'reactivate')}>
                            Reactivează
                          </Button>
                        </>
                      ) : (
                        <>
                          <span className="muted">Activ</span>
                          {!isSelf && !account.adminIsFixed && (
                            <Button small onClick={() => changeState(account, 'leave')}>
                              Marchează plecat
                            </Button>
                          )}
                        </>
                      )}
                    </span>
                  </td>
                </tr>
              )
            })}
          </tbody>
      </DataTable>
      <datalist id="departments">
        {departments.map((name) => (
          <option key={name} value={name} />
        ))}
      </datalist>
      <p className="muted team-note">
        Pentru conturile de domeniu și Keycloak, departamentul și rolurile stabilite în Active Directory sau în Keycloak se
        reaplică la fiecare conectare și pot înlocui ce setezi aici.
      </p>
    </div>
  )
}
