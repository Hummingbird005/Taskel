import type { DiskKind } from '../api/admin'

export const DISK_NAMES: Record<DiskKind, string> = {
  files: 'discul cu fișierele atașate',
  backups: 'discul cu copiile de siguranță',
  both: 'discul cu fișierele atașate și copiile de siguranță',
}
