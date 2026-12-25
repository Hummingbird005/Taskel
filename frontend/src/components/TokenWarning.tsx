import { useEffect, useState } from 'react'
import { tokensApi, type ApiToken } from '../api/tokens'
import { expiresIn, expiresSoon } from '../lib/tokens'
import { countLabel } from '../lib/text'
import Banner from './ui/Banner'

const CHECK_MS = 60 * 60_000

function warning(tokens: ApiToken[]): string | null {
  const soon = tokens
    .filter((t) => expiresSoon(t.expiresAt))
    .sort((a, b) => a.expiresAt!.localeCompare(b.expiresAt!))
  if (soon.length === 0) return null
  const when = expiresIn(soon[0].expiresAt!)
  return soon.length === 1
    ? `Token-ul API „${soon[0].name}” expiră ${when}. Prelungește-l ca să poți trimite în continuare din Outlook.`
    : `${countLabel(soon.length, 'token API expiră', 'token-uri API expiră')} în curând, primul ${when}. Prelungește-le ca să poți trimite în continuare din Outlook.`
}

/** Tells the user, on any page, that one of their API tokens is about to expire. Says nothing when it cannot find out. */
export default function TokenWarning({
  closed,
  onClose,
  onOpen,
}: {
  /** The warning the user closed; another one, such as the next day's, shows again. */
  closed: string | null
  onClose: (text: string) => void
  onOpen: () => void
}) {
  const [text, setText] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    function check() {
      tokensApi
        .list()
        .then((tokens) => {
          if (!cancelled) setText(warning(tokens))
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
    <Banner tone="info" onClose={() => onClose(text)}>
      {text}{' '}
      <button type="button" className="link" onClick={onOpen}>
        Deschide Integrări
      </button>
    </Banner>
  )
}
