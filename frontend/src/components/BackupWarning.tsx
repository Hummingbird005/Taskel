import { useEffect, useState } from 'react'
import { adminApi, type BackupWarnings } from '../api/admin'
import { formatDateTime } from '../lib/dates'
import { DISK_NAMES } from '../lib/disks'
import { formatBytes } from '../lib/text'
import Banner from './ui/Banner'

const CHECK_MS = 5 * 60_000

type Kind = 'copy' | 'disk'

/** What to say of each; `id` changes when there is something new to say, not with every megabyte. */
function problems(status: BackupWarnings): { kind: Kind; id: string; text: string }[] {
  const found: { kind: Kind; id: string; text: string }[] = []
  if (status.stale) {
    found.push({
      kind: 'copy',
      id: `copy ${status.lastGoodAt}`,
      text: status.lastGoodAt
        ? `Ultima copie de siguranță reușită este din ${formatDateTime(status.lastGoodAt)}.`
        : 'Nu există încă nicio copie de siguranță reușită.',
    })
  }
  if (status.lowDisks.length > 0) {
    found.push({
      kind: 'disk',
      id: `disk ${status.lowDisks.map((d) => d.kind).join(' ')}`,
      text: status.lowDisks
        .map((d) => `Se termină spațiul pe ${DISK_NAMES[d.kind]}: mai sunt liberi ${formatBytes(d.freeBytes)}.`)
        .join(' '),
    })
  }
  return found
}

/** Tells an administrator, on any page, that copies are not made or a disk is almost full. Says nothing when it cannot find out. */
export default function BackupWarning({ onOpenSettings }: { onOpenSettings: () => void }) {
  const [status, setStatus] = useState<BackupWarnings | null>(null)
  const [closed, setClosed] = useState<string[]>([])

  useEffect(() => {
    let cancelled = false
    function check() {
      adminApi
        .backupWarnings()
        .then((loaded) => {
          if (!cancelled) setStatus(loaded)
        })
        .catch(() => {})
    }
    check()
    const timer = window.setInterval(check, CHECK_MS)
    window.addEventListener('focus', check)
    return () => {
      cancelled = true
      window.clearInterval(timer)
      window.removeEventListener('focus', check)
    }
  }, [])

  if (!status) return null
  return problems(status)
    .filter(({ id }) => !closed.includes(id))
    .map(({ kind, id, text }) => (
      <Banner key={kind} onClose={() => setClosed((ids) => [...ids, id])}>
        {text}{' '}
        <button type="button" className="link" onClick={onOpenSettings}>
          Vezi detalii
        </button>
      </Banner>
    ))
}
