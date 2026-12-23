import { useEffect, useRef, useState } from 'react'
import { ApiError } from '../api/client'
import { attachmentsApi, DEFAULT_ATTACHMENT_LIMITS, previewKind, uploadErrorText, type AttachmentLimits } from '../api/attachments'
import { projectFilesApi, type ProjectFile, type ProjectFiles as Files } from '../api/projects'
import { formatBytes } from '../lib/text'
import { formatTimestamp } from '../lib/dates'
import AttachmentViewer from './AttachmentViewer'
import Icon from './Icon'
import Button from './ui/Button'

interface Props {
  projectId: string
  onSessionExpired: () => void
}

/**
 * The project's documents (a brief, contracts, presentations): everyone who sees the project reads them; its people
 * add them, and whoever added one, or manages the project, removes it. PDF files and pictures open in the viewer.
 */
export default function ProjectFiles({ projectId, onSessionExpired }: Props) {
  const input = useRef<HTMLInputElement>(null)
  const [data, setData] = useState<{ id: string; files: Files } | null>(null)
  const [limits, setLimits] = useState<AttachmentLimits>(DEFAULT_ATTACHMENT_LIMITS)
  const [uploading, setUploading] = useState<{ name: string; fraction: number } | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [viewing, setViewing] = useState<number | null>(null)
  // Read through a ref, so a new callback from the parent does not reload the list.
  const expired = useRef(onSessionExpired)
  useEffect(() => {
    expired.current = onSessionExpired
  })

  useEffect(() => {
    let cancelled = false
    projectFilesApi
      .list(projectId)
      .then((files) => {
        if (!cancelled) setData({ id: projectId, files })
      })
      .catch((err) => {
        if (cancelled) return
        if (err instanceof ApiError && err.status === 401) expired.current()
        else setError('Nu am putut încărca fișierele proiectului.')
      })
    attachmentsApi.limits().then((loaded) => !cancelled && setLimits(loaded)).catch(() => {})
    return () => {
      cancelled = true
    }
  }, [projectId])

  const current = data?.id === projectId ? data.files : null
  const files = current?.files ?? []
  const viewable = files.filter((f) => previewKind(f.fileName) !== null)
  const urlOf = (file: { id: string }) => projectFilesApi.downloadUrl(projectId, file.id)
  const update = (change: (files: ProjectFile[]) => ProjectFile[]) =>
    setData((prev) => (prev && prev.id === projectId ? { ...prev, files: { ...prev.files, files: change(prev.files.files) } } : prev))

  async function add(picked: File[]) {
    if (picked.length === 0 || !current) return
    if (files.length + picked.length > current.maxFiles) {
      setError(`Un proiect poate avea cel mult ${current.maxFiles} fișiere.`)
      return
    }
    const tooLarge = picked.find((f) => f.size > limits.maxFileSizeBytes)
    if (tooLarge) {
      setError(`„${tooLarge.name}” depășește limita de ${limits.maxFileSizeMb} MB pe fișier.`)
      return
    }
    setError(null)
    for (const file of picked) {
      setUploading({ name: file.name, fraction: 0 })
      try {
        const added = await projectFilesApi.upload(projectId, file, (fraction) => setUploading({ name: file.name, fraction }))
        update((list) => [added, ...list])
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) onSessionExpired()
        else if (err instanceof ApiError && err.status === 409) setError(err.message.includes('closed') ? 'Proiectul e încheiat.' : `Un proiect poate avea cel mult ${current.maxFiles} fișiere.`)
        else if (err instanceof ApiError && err.status === 403) setError('Doar oamenii proiectului îi pot adăuga fișiere.')
        else setError(uploadErrorText(err, file.name, limits))
        break
      }
    }
    setUploading(null)
  }

  async function remove(file: ProjectFile) {
    if (!window.confirm(`Ștergi fișierul „${file.fileName}” din proiect?`)) return
    try {
      await projectFilesApi.remove(projectId, file.id)
      setError(null)
      update((list) => list.filter((f) => f.id !== file.id))
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) onSessionExpired()
      else setError(`Nu am putut șterge „${file.fileName}”.`)
    }
  }

  return (
    <section className="project-files" aria-label="Fișierele proiectului">
      <div className="project-milestones-head">
        <h3>Fișiere</h3>
        {current?.canAdd && (
          <>
            <input
              ref={input}
              type="file"
              multiple
              hidden
              onChange={(e) => {
                const picked = [...(e.target.files ?? [])]
                e.target.value = ''
                void add(picked)
              }}
            />
            <Button onClick={() => input.current?.click()} disabled={uploading !== null || files.length >= current.maxFiles}>
              <Icon name="paperclip" />
              Adaugă fișier
            </Button>
          </>
        )}
      </div>
      {current && files.length === 0 && (
        <p className="muted">
          {current.canAdd
            ? `Documentele întregului proiect: caietul de sarcini, contracte, prezentări. Cel mult ${limits.maxFileSizeMb} MB pe fișier.`
            : 'Niciun fișier.'}
        </p>
      )}
      {files.length > 0 && (
        <ul className="attachment-list">
          {files.map((file) => (
            <li key={file.id}>
              <Icon name={previewKind(file.fileName) ? 'eye' : 'paperclip'} size={15} />
              {previewKind(file.fileName) ? (
                <button type="button" className="attachment-open" onClick={() => setViewing(viewable.indexOf(file))} title={`Deschide ${file.fileName}`}>
                  {file.fileName}
                </button>
              ) : (
                <a href={urlOf(file)} download={file.fileName} title={`Descarcă ${file.fileName}`}>
                  {file.fileName}
                </a>
              )}
              <span className="attachment-meta">
                {formatBytes(file.size)}
                {file.uploadedBy && ` · ${file.uploadedBy.displayName}`}
                <span className="project-file-date"> · {formatTimestamp(file.uploadedAt)}</span>
              </span>
              {previewKind(file.fileName) && (
                <a className="attachment-download" href={urlOf(file)} download={file.fileName} aria-label={`Descarcă ${file.fileName}`} title="Descarcă">
                  <Icon name="download" size={15} />
                </a>
              )}
              {file.canDelete && (
                <button
                  type="button"
                  className="attachment-remove"
                  onClick={() => void remove(file)}
                  aria-label={`Șterge fișierul ${file.fileName}`}
                  title="Șterge fișierul"
                >
                  <Icon name="close" size={15} />
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {uploading && (
        <output className="upload-progress">
          <span>
            Se încarcă „{uploading.name}”… {Math.round(uploading.fraction * 100)}%
          </span>
          <progress value={uploading.fraction} max={1} aria-label={`Încărcare ${uploading.name}`} />
        </output>
      )}
      {error && (
        <p className="error attachment-error" role="alert">
          {error}
        </p>
      )}
      {viewing !== null && viewable.length > 0 && (
        <AttachmentViewer files={viewable} start={viewing} urlOf={urlOf} onClose={() => setViewing(null)} />
      )}
    </section>
  )
}
