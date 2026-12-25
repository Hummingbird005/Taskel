import { describe, expect, it } from 'vitest'
import type { BackupWarnings, OutgoingEmails } from '../api/admin'
import { serverProblems } from './serverProblems'

const emails: OutgoingEmails = { sending: true, waiting: 0, stuck: false, lastError: null, failed: 0, failedByServer: 0, failedEmails: [] }
const backups: BackupWarnings = { stale: false, lastGoodAt: null, lowDisks: [] }

describe('serverProblems', () => {
  it('finds none when all is well, or when nothing could be read', () => {
    expect(serverProblems(emails, backups)).toEqual([])
    expect(serverProblems(null, null)).toEqual([])
  })

  it('names emails that do not leave rather than counting them', () => {
    expect(serverProblems({ ...emails, stuck: true, failedByServer: 3 }, null)).toEqual([
      'Notificările pe email nu pleacă de peste o oră. Verifică serverul de email.',
    ])
    expect(serverProblems({ ...emails, failed: 5, failedByServer: 1 }, null)).toEqual([
      '1 notificare pe email nu a putut fi trimisă la timp.',
    ])
  })

  it('says nothing of emails refused for their address: the server works', () => {
    expect(serverProblems({ ...emails, failed: 2 }, null)).toEqual([])
  })

  it('lists missing copies and each full disk', () => {
    const disk = { freeBytes: 1024 ** 3, totalBytes: 100 * 1024 ** 3, isLow: true }
    const found = serverProblems(null, { ...backups, stale: true, lowDisks: [{ kind: 'files', ...disk }, { kind: 'backups', ...disk }] })
    expect(found).toHaveLength(3)
    expect(found[0]).toBe('Nu există încă nicio copie de siguranță reușită.')
    expect(found[1]).toContain('discul cu fișierele atașate')
    expect(found[2]).toContain('discul cu copiile de siguranță')
  })
})
