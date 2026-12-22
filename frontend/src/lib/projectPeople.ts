import { useEffect, useState } from 'react'
import { projectsApi, type ProjectDetail } from '../api/projects'
import type { GroupListItem } from '../api/groups'
import { rememberPeople } from './people'

/** Projects already read, with their people: choosing one again needs no new request. */
const cache = new Map<string, Promise<ProjectDetail>>()

function loadProject(id: string): Promise<ProjectDetail> {
  let pending = cache.get(id)
  if (!pending) {
    pending = projectsApi.get(id)
    cache.set(id, pending)
    // A failed read is asked again next time.
    pending.catch(() => cache.delete(id))
  }
  return pending
}

/** Forgets what was read about a project, after its people changed. */
export function forgetProject(id: string) {
  cache.delete(id)
}

/**
 * A project with its people, for offering only them in a picker; null while it loads, when it cannot be read, or
 * when there is no project. Without it the picker offers everyone, and the server still refuses someone outside it.
 */
export function useProject(id: string | null | undefined): ProjectDetail | null {
  const [project, setProject] = useState<ProjectDetail | null>(null)
  useEffect(() => {
    if (!id) return
    let cancelled = false
    loadProject(id)
      .then((detail) => {
        if (cancelled) return
        rememberPeople(detail.people)
        setProject(detail)
      })
      .catch(() => {})
    return () => {
      cancelled = true
    }
  }, [id])
  return id && project?.id === id ? project : null
}

/** The groups a project's task can go to: its own, among those offered. */
export const groupsOfProject = (groups: GroupListItem[], project: ProjectDetail | null) =>
  project ? groups.filter((g) => project.groups.some((pg) => pg.id === g.id)) : groups
