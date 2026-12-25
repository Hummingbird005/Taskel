import { useEffect, useState } from 'react'
import { adminApi, type OutgoingEmails } from '../api/admin'
import { countLabel } from '../lib/text'
import Banner from './ui/Banner'

const CHECK_MS = 5 * 60_000

function problem(status: OutgoingEmails): string | null {
  if (status.stuck) return 'Notificările pe email nu pleacă de peste o oră. Verifică serverul de email.'
  const n = status.failedByServer
  if (n === 0) return null
  return `${countLabel(n, 'notificare pe email nu a putut fi trimisă', 'notificări pe email nu au putut fi trimise')} la timp.`
}

/** Tells an administrator, on any page, that notifications do not leave. Says nothing when it cannot find out. */
export default function EmailWarning({ onOpenSettings }: { onOpenSettings: () => void }) {
  const [text, setText] = useState<string | null>(null)
  const [closed, setClosed] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    function check() {
      adminApi
        .outgoingEmails()
        .then((status) => {
          if (!cancelled) setText(problem(status))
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

  if (!text || text === closed) return null
  return (
    <Banner onClose={() => setClosed(text)}>
      {text}{' '}
      <button type="button" className="link" onClick={onOpenSettings}>
        Vezi detalii
      </button>
    </Banner>
  )
}
