import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { TaskDraft, TaskItem } from '../api/tasks'
import { DEFAULT_ATTACHMENT_LIMITS as LIMITS } from '../api/attachments'
import { ana, aTask, changedMeanwhile, dan, maria, problem, sales, serve, type Answer, type Call } from '../testing/tasks'
import { addTask, claimTask, taskActions } from './taskActions'

/** The workspace as the actions see it: a list, and what was said to the user. */
function workspace(...tasks: TaskItem[]) {
  const state = { tasks, notice: null as string | null, error: null as string | null, refreshed: 0, closed: 0, expired: 0 }
  const context = {
    setTasks: (update: (prev: TaskItem[]) => TaskItem[]) => void (state.tasks = update(state.tasks)),
    setNotice: (notice: string | null) => void (state.notice = notice),
    setError: (error: string | null) => void (state.error = error),
    closeTask: () => void state.closed++,
    refresh: async () => void state.refreshed++,
    onSessionExpired: () => void state.expired++,
  }
  return { state, context }
}

const draftOf = (task: TaskItem, changes: Partial<TaskDraft> = {}): TaskDraft => ({
  title: task.title, startDate: task.startDate, dueDate: task.dueDate, priority: task.priority, tags: task.tags, ...changes,
})

const steps = (calls: Call[]) => calls.map((c) => `${c.method} ${c.path}`)

/** Confirms or refuses the question asked before closing other people's tasks. */
const answerConfirm = (answer: boolean) => {
  const confirm = vi.fn((_question: string) => answer)
  vi.stubGlobal('window', { confirm })
  return confirm
}

describe('saving', () => {
  const task = aTask({ version: 7 })

  it('sends the version the form was opened with, not the one the list has now', async () => {
    const calls = serve(() => [200, { ...task, title: 'Nou', version: 8 }])
    const { state, context } = workspace(task)
    const edited = { version: 5 }

    expect(await taskActions(context, task).save(draftOf(task, { title: 'Nou' }), edited)).toBeNull()

    expect(steps(calls)).toEqual(['PUT /tasks/t1'])
    expect(calls[0].body).toMatchObject({ title: 'Nou', version: 5, isCompleted: false })
    expect(state.tasks[0].title).toBe('Nou')
    expect(edited.version).toBe(8)
  })

  it('does not write over what someone else changed: reads the task again and says why', async () => {
    const calls = serve(({ method }) => (method === 'PUT' ? changedMeanwhile : [200, { ...task, isCompleted: true, version: 9 }]))
    const { state, context } = workspace(task)

    const failure = await taskActions(context, task).save(draftOf(task), { version: 7 })

    expect(failure).toContain('Altcineva a schimbat task-ul cât timp îl editai')
    expect(steps(calls)).toEqual(['PUT /tasks/t1', 'GET /tasks/t1'])
    expect(state.tasks[0].isCompleted).toBe(true)
  })

  it('reads the whole list again when the changed task cannot be read any more', async () => {
    serve(({ method }) => (method === 'PUT' ? changedMeanwhile : problem(404, 'Not found')))
    const { state, context } = workspace(task)
    await taskActions(context, task).save(draftOf(task), { version: 7 })
    expect(state.refreshed).toBe(1)
  })

  it('leaves the old project, then changes hands, then joins the new project', async () => {
    const inProject = aTask({ project: { id: 'p1', name: 'Vechi' } as TaskItem['project'] })
    let version = 1
    const calls = serve(() => [200, { ...inProject, version: ++version }])
    const { context } = workspace(inProject)
    const edited = { version: 1 }

    await taskActions(context, inProject).save(draftOf(inProject, { assigneeId: 'dan', groupId: null, projectId: 'p2', milestoneId: 'm2' }), edited)

    expect(steps(calls)).toEqual(['PUT /tasks/t1', 'PUT /tasks/t1/project', 'PUT /tasks/t1/assignee', 'PUT /tasks/t1/project'])
    expect(calls.slice(1).map((c) => c.body)).toEqual([
      { projectId: null, milestoneId: null },
      { assigneeId: 'dan', groupId: null },
      { projectId: 'p2', milestoneId: 'm2' },
    ])
    expect(edited.version).toBe(5)
  })

  it('can be tried again after a later step is refused', async () => {
    let refuse = true
    let version = 7
    const calls = serve(({ path, body }): Answer => {
      if (path.endsWith('/assignee') && refuse) return problem(400, 'The user does not exist.')
      if (path === '/tasks/t1' && (body as { version: number }).version !== version) return changedMeanwhile
      return [200, { ...task, version: ++version }]
    })
    const { context } = workspace(task)
    const edited = { version: 7 }
    const save = () => taskActions(context, task).save(draftOf(task, { assigneeId: 'dan' }), edited)

    expect(await save()).toBe('Nu am putut salva task-ul.')
    refuse = false
    expect(await save()).toBeNull()
    expect(calls).toHaveLength(4)
  })

  it('asks for nothing more when who has it and its project stay the same', async () => {
    const given = aTask({ assignee: dan, group: sales, project: { id: 'p1', name: 'P' } as TaskItem['project'] })
    const calls = serve(() => [200, given])
    // A group task someone took shows in the form as that person's.
    await taskActions(workspace(given).context, given).save(draftOf(given, { assigneeId: 'dan', groupId: null, projectId: 'p1' }), { version: 1 })
    expect(calls).toHaveLength(1)
  })

  it('says a day is full, and reads the list again after a level that may have moved others', async () => {
    const { state, context } = workspace(task)
    serve(() => problem(409, 'No room.'))
    expect(await taskActions(context, task).save(draftOf(task, { priorityLevel: 1 }), { version: 7 })).toContain('nivelul 20')
    expect(state.refreshed).toBe(0)
    serve(() => [200, task])
    expect(await taskActions(context, task).save(draftOf(task, { priorityLevel: 1 }), { version: 7 })).toBeNull()
    expect(state.refreshed).toBe(1)
  })
})

describe('completing', () => {
  const emailTask = aTask({ sourceEmailAddress: 'client@example.com', replyTo: 'client@example.com' })
  const open = { group: null, state: 'open' as const, dueDate: null, answer: null, completedAt: null }
  const distributed = aTask({ distributions: [{ ...open, taskId: 'c1', assignee: dan }, { ...open, taskId: 'c2', assignee: maria }] })

  it('sends the answer with its files', async () => {
    const calls = serve(() => [200, { ...emailTask, isCompleted: true }])
    const { state, context } = workspace(emailTask)
    expect(await taskActions(context, emailTask).complete('Gata.', ['f1'])).toBeNull()
    expect(calls[0]).toMatchObject({ path: '/tasks/t1/complete', body: { response: 'Gata.', closeDistributions: false, attachmentIds: ['f1'] } })
    expect(state.tasks[0].isCompleted).toBe(true)
  })

  it.each([
    [503, 'nu este configurată'],
    [502, 'nu a putut fi trimis'],
    [409, 'deja finalizat'],
    [400, 'obligatoriu'],
    [500, 'nu a fost finalizat'],
  ])('explains a refusal with status %i', async (status, text) => {
    serve(({ method }) => (method === 'POST' ? problem(status, 'No') : [200, emailTask]))
    const { state, context } = workspace(emailTask)
    expect(await taskActions(context, emailTask).complete('Gata.')).toContain(text)
    expect(state.tasks[0].isCompleted).toBe(false)
  })

  it('shows the task as completed when a colleague completed it first', async () => {
    serve(({ method }) => (method === 'POST' ? problem(409, 'Already completed') : [200, { ...emailTask, isCompleted: true }]))
    const { state, context } = workspace(emailTask)
    await taskActions(context, emailTask).complete('Gata.')
    expect(state.tasks[0].isCompleted).toBe(true)
  })

  it('asks before closing the tasks of those who have not answered', async () => {
    const calls = serve(() => [200, { ...distributed, isCompleted: true }])
    const { state, context } = workspace(distributed)

    const refused = answerConfirm(false)
    expect(await taskActions(context, distributed).complete(null)).toBeNull()
    expect(refused.mock.calls[0][0]).toContain('2 persoane')
    expect(calls).toHaveLength(0)

    answerConfirm(true)
    await taskActions(context, distributed).complete(null)
    expect(calls[0].body).toMatchObject({ closeDistributions: true })
    expect(state.refreshed).toBe(1)
  })

  it('says where the answer went: to the distributor, or back with the task', async () => {
    const copy = aTask({ access: 'assignee', answersTo: ana })
    serve(() => [200, copy])
    const first = workspace(copy)
    await taskActions(first.context, copy).complete('Gata.')
    expect(first.state).toMatchObject({ notice: 'Răspuns trimis lui Ana Pop.', closed: 0 })

    const returning = aTask({ access: 'assignee', returnsTo: dan })
    const second = workspace(returning)
    await taskActions(second.context, returning).complete('Gata.')
    expect(second.state.notice).toContain('înapoi la Dan Rus')
    expect(second.state.closed).toBe(1)
  })
})

describe('any action', () => {
  const task = aTask()

  it('ends the session instead of showing an error when it expired', async () => {
    serve(() => problem(401, 'Unauthorized'))
    const { state, context } = workspace(task)
    expect(await taskActions(context, task).wait('Aștept')).toBeNull()
    expect(await taskActions(context, task).complete(null)).toBeNull()
    expect(state).toMatchObject({ expired: 2, error: null })
  })

  it('says so when the server cannot be reached', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('Failed to fetch') })
    const { context } = workspace(task)
    expect(await taskActions(context, task).resume()).toContain('Nu am putut contacta serverul')
    expect(await taskActions(context, task).complete(null)).toContain('Nu am putut contacta serverul')
  })

  it('explains a task that is gone or no longer theirs', async () => {
    const { context } = workspace(task)
    serve(() => problem(404, 'x'))
    expect(await taskActions(context, task).resume()).toContain('nu mai există')
    serve(() => problem(403, 'x'))
    expect(await taskActions(context, task).resume()).toContain('nu mai este la tine')
  })

  it('keeps the inbox state the answer does not carry, read and moved up', async () => {
    const inbox = { unread: true, lastActivityAt: '2026-01-01T00:00:00Z', latest: null, readAt: null }
    const unread = aTask({ inbox })
    serve(() => [200, aTask({ state: 'waiting' })])
    const { state, context } = workspace(unread)
    await taskActions(context, unread).wait('Aștept')
    expect(state.tasks[0]).toMatchObject({ state: 'waiting', inbox: { unread: false } })
    expect(state.tasks[0].inbox!.lastActivityAt > inbox.lastActivityAt).toBe(true)
  })
})

describe('reopening', () => {
  it('refuses, with the task read again, when it changed in the meantime', async () => {
    const done = aTask({ isCompleted: true, version: 3 })
    const calls = serve(({ method }) => (method === 'PUT' ? changedMeanwhile : [200, { ...done, title: 'Altul' }]))
    const { state, context } = workspace(done)
    expect(await taskActions(context, done).reopen()).toContain('s-a schimbat între timp')
    expect(calls[0].body).toMatchObject({ isCompleted: false, version: 3 })
    expect(state.tasks[0].title).toBe('Altul')
  })
})

describe('group tasks', () => {
  const waiting = aTask({ access: 'group', createdBy: dan, group: sales })

  it('are taken, and the others are told who was first', async () => {
    const { state, context } = workspace(waiting)
    serve(() => [200, { ...waiting, access: 'assignee', assignee: ana }])
    expect(await claimTask(context, waiting)).toBeNull()
    expect(state.tasks[0].access).toBe('assignee')
    expect(state.notice).toContain('Ai preluat „Ofertă”')

    serve(() => problem(409, 'Not waiting'))
    expect(await claimTask(context, waiting)).toContain('preluat între timp de altcineva')
    expect(state.refreshed).toBe(1)
  })

  it('go back to their group', async () => {
    serve(() => [200, waiting])
    const { state, context } = workspace(waiting)
    expect(await taskActions(context, waiting).release()).toBeNull()
    expect(state).toMatchObject({ closed: 1, refreshed: 1, notice: '„Ofertă” s-a întors la grupul Vânzări.' })
  })
})

describe('deleting', () => {
  it('takes the task off the list only when the server did', async () => {
    const task = aTask()
    const { state, context } = workspace(task, aTask({ id: 't2' }))
    serve(() => problem(403, 'x'))
    expect(await taskActions(context, task).remove()).toContain('Doar persoana care a creat')
    expect(state.tasks).toHaveLength(2)
    serve(() => [204])
    expect(await taskActions(context, task).remove()).toBeNull()
    expect(state.tasks.map((t) => t.id)).toEqual(['t2'])
  })
})

describe('distributing', () => {
  it('explains what is wrong with the people chosen', async () => {
    const task = aTask()
    const { state, context } = workspace(task)
    const distribute = () => taskActions(context, task).distribute(['dan'], null, null)
    serve(() => problem(400, 'x', { errors: { Recipients: ['They have an open copy already.'] } }))
    expect(await distribute()).toContain('are deja task-ul')
    serve(() => problem(400, 'x', { errors: { Recipients: ['The user does not exist.'] } }))
    expect(await distribute()).toContain('nu mai există')
    serve(() => [200, task])
    expect(await distribute()).toBeNull()
    // The copies come with the list.
    expect(state.refreshed).toBe(1)
  })
})

describe('adding', () => {
  let place: ReturnType<typeof workspace>
  beforeEach(() => void (place = workspace()))
  const draft = draftOf(aTask())

  it.each([
    [aTask(), 'Task adăugat: „Ofertă”.'],
    [aTask({ assignee: dan }), 'Task alocat către Dan Rus. Îl găsești la „Delegate”.'],
    [aTask({ group: sales }), 'Task dat grupului Vânzări. Îl găsești la „Delegate” până îl preia cineva.'],
  ])('says where the task went (%#)', async (created, notice) => {
    serve(() => [201, created])
    expect(await addTask(place.context, draft, [], LIMITS)).toBe(true)
    expect(place.state).toMatchObject({ notice, error: null, tasks: [created] })
  })

  it('keeps the form open when the task was not created', async () => {
    serve(() => problem(409, 'Full'))
    expect(await addTask(place.context, draft, [], LIMITS)).toBe(false)
    expect(place.state.error).toContain('nivelul 20')
    serve(() => problem(401, 'x'))
    expect(await addTask(place.context, draft, [], LIMITS)).toBe(false)
    expect(place.state).toMatchObject({ expired: 1, tasks: [] })
  })
})
