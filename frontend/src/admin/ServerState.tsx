import { useEffect, useState } from 'react'
import { adminApi, type Backups, type OutgoingEmails } from '../api/admin'
import { ApiError } from '../api/client'
import Banner from '../components/ui/Banner'
import Panel from '../components/ui/Panel'
import { TableSkeleton } from '../components/ui/Skeleton'
import { formatDateTime } from '../lib/dates'
import { DISK_NAMES } from '../lib/disks'
import { countLabel, formatBytes } from '../lib/text'

function emailText({ sending, waiting, failed }: OutgoingEmails): string {
  if (!sending) return 'Taskel nu trimite notificări: sunt oprite sau nu este setat un server de email.'
  if (waiting === 0 && failed === 0) return 'Toate notificările au plecat.'
  return [
    waiting > 0 && `${countLabel(waiting, 'notificare așteaptă', 'notificări așteaptă')} să plece.`,
    failed > 0 &&
      `${countLabel(failed, 'notificare nu a putut fi trimisă', 'notificări nu au putut fi trimise')} în ultimele 7 zile.`,
  ]
    .filter(Boolean)
    .join(' ')
}

function backupText({ folder, copies, nextAt, running }: Backups): string {
  if (!folder) return 'Nu se fac copii de siguranță: pe server nu este setat un folder pentru ele.'
  if (running) return 'Se face o copie acum.'
  return [
    copies.length > 0 ? `Ultima copie este din ${formatDateTime(copies[0].at)}.` : 'Nu există încă nicio copie.',
    nextAt && `Următoarea se face la ${formatDateTime(nextAt)}.`,
  ]
    .filter(Boolean)
    .join(' ')
}

const capital = (text: string) => text.charAt(0).toUpperCase() + text.slice(1)

/** The administration's first page: what needs attention, then how the emails, the backups and the disks are. */
export default function ServerState({ problems, onSessionExpired }: { problems: string[]; onSessionExpired: () => void }) {
  const [emails, setEmails] = useState<OutgoingEmails | null>(null)
  const [backups, setBackups] = useState<Backups | null>(null)
  const [error, setError] = useState(false)

  useEffect(() => {
    let cancelled = false
    function failed(err: unknown) {
      if (cancelled) return
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(true)
    }
    adminApi
      .outgoingEmails()
      .then((loaded) => !cancelled && setEmails(loaded))
      .catch(failed)
    adminApi
      .backups()
      .then((loaded) => !cancelled && setBackups(loaded))
      .catch(failed)
    return () => {
      cancelled = true
    }
  }, [onSessionExpired])

  if (!error && (!emails || !backups)) return <TableSkeleton />
  // Emails or copies that are not set up are no problem to report, but nothing to call well either.
  const allWell = problems.length === 0 && emails?.sending && backups?.folder
  return (
    <div className="system-settings">
      {error && <Banner>Nu am putut citi toată starea serverului. Reîncarcă pagina.</Banner>}
      {problems.map((text) => (
        <Banner key={text}>{text}</Banner>
      ))}
      {allWell && <p className="muted settings-intro">Nicio problemă semnalată.</p>}
      {emails && (
        <Panel title="Emailuri">
          <p>{emailText(emails)}</p>
          <a className="link" href="#setari">Setările de email</a>
        </Panel>
      )}
      {backups && (
        <Panel title="Copii de siguranță">
          <p>{backupText(backups)}</p>
          <a className="link" href="#setari">Copiile și planul lor</a>
        </Panel>
      )}
      {backups && backups.disks.length > 0 && (
        <Panel title="Spațiu pe disc">
          {backups.disks.map((disk) => (
            <p key={disk.kind}>
              {capital(DISK_NAMES[disk.kind])}: {formatBytes(disk.freeBytes)} liberi din {formatBytes(disk.totalBytes)}.
            </p>
          ))}
        </Panel>
      )}
    </div>
  )
}
