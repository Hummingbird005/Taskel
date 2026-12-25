import { useEffect, useState } from 'react'
import { adminApi, type BackupWarnings, type OutgoingEmails } from '../api/admin'
import { serverProblems } from './serverProblems'

const CHECK_MS = 5 * 60_000

/** What needs an administrator, checked every few minutes. Says nothing about what it cannot find out. */
export function useServerProblems(): string[] {
  const [emails, setEmails] = useState<OutgoingEmails | null>(null)
  const [backups, setBackups] = useState<BackupWarnings | null>(null)

  useEffect(() => {
    let cancelled = false
    function check() {
      adminApi
        .outgoingEmails()
        .then((loaded) => !cancelled && setEmails(loaded))
        .catch(() => {})
      adminApi
        .backupWarnings()
        .then((loaded) => !cancelled && setBackups(loaded))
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

  return serverProblems(emails, backups)
}
