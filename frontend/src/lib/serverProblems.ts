import type { BackupWarnings, OutgoingEmails } from '../api/admin'
import { formatDateTime } from './dates'
import { DISK_NAMES } from './disks'
import { countLabel, formatBytes } from './text'

/** What about the server needs an administrator, in words. */
export function serverProblems(emails: OutgoingEmails | null, backups: BackupWarnings | null): string[] {
  const found: string[] = []
  if (emails?.stuck) found.push('Notificările pe email nu pleacă de peste o oră. Verifică serverul de email.')
  else if (emails && emails.failedByServer > 0) {
    const count = countLabel(emails.failedByServer, 'notificare pe email nu a putut fi trimisă', 'notificări pe email nu au putut fi trimise')
    found.push(`${count} la timp.`)
  }
  if (backups?.stale) {
    found.push(
      backups.lastGoodAt
        ? `Ultima copie de siguranță reușită este din ${formatDateTime(backups.lastGoodAt)}.`
        : 'Nu există încă nicio copie de siguranță reușită.',
    )
  }
  for (const disk of backups?.lowDisks ?? []) {
    found.push(`Se termină spațiul pe ${DISK_NAMES[disk.kind]}: mai sunt liberi ${formatBytes(disk.freeBytes)}.`)
  }
  return found
}
