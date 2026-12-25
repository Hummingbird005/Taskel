import { describe, expect, it } from 'vitest'
import type { Distribution, TaskForward, TaskItem } from '../api/tasks'
import { aMessage, ana, aTask, dan, maria } from '../testing/tasks'
import { buildThread, emailSender, foldedKeys, type ThreadEvent, type ThreadMessage } from './thread'

const EMAIL = 'De la: "Ion Client" <ion@client.ro>\r\nPrimit: 2026-03-01 17:45\r\n\r\nBună ziua,\r\nVă rog oferta.'

const copy = (taskId: string, assignee: typeof dan, state: Distribution['state'] = 'open'): Distribution => ({
  taskId, assignee, group: null, state, dueDate: null, answer: null, completedAt: null,
})

const messagesOf = (task: TaskItem, messages = [] as Parameters<typeof buildThread>[1], canSendBack = false) =>
  buildThread(task, messages, canSendBack).filter((i): i is ThreadMessage => i.type === 'message')
const eventsOf = (task: TaskItem, messages = [] as Parameters<typeof buildThread>[1]) =>
  buildThread(task, messages, false).filter((i): i is ThreadEvent => i.type === 'event')

describe('the email a task came from', () => {
  it('is read from its first lines', () => {
    expect(emailSender(aTask({ description: EMAIL }))).toEqual({
      from: { name: 'Ion Client', email: 'ion@client.ro' },
      body: 'Bună ziua,\r\nVă rog oferta.',
      received: '2026-03-01T17:45:00',
    })
  })

  it('is known by the address alone when the first line is missing', () => {
    expect(emailSender(aTask({ description: 'Bună', sourceEmailAddress: 'x@client.ro' }))).toEqual({
      from: { name: 'x@client.ro', email: 'x@client.ro' }, body: 'Bună', received: null,
    })
  })

  it('is not seen in a task written in Taskel', () => {
    expect(emailSender(aTask({ description: 'De la: Ion, sună-l' }))).toBeNull()
  })
})

describe('the thread', () => {
  it('starts with the email and ends with the answer sent to its sender', () => {
    const task = aTask({
      description: EMAIL, sourceEmailAddress: 'ion@client.ro', isCompleted: true, state: 'completed',
      completedAt: '2026-03-05T09:00:00Z', completionResponse: 'Oferta e atașată.',
    })
    const [first, last] = messagesOf(task)
    expect(first).toMatchObject({ original: true, from: { name: 'Ion Client' }, to: [{ name: 'Ana Pop' }], shownAt: '2026-03-01T17:45:00' })
    expect(last).toMatchObject({ key: 'completed', from: { name: 'Ana Pop' }, to: [{ email: 'ion@client.ro' }], text: 'Oferta e atașată.' })
  })

  it('is in the order things happened, whatever they are', () => {
    const step: TaskForward = {
      from: dan, toUser: maria, toGroup: null, note: null, at: '2026-03-04T08:00:00Z',
      isReturn: false, returnPending: false, onLeave: false, handedOver: false,
    }
    const task = aTask({ assignee: maria, forwards: [step] })
    const thread = buildThread(task, [aMessage({ id: 'before', at: '2026-03-03T08:00:00Z' }), aMessage({ id: 'after', at: '2026-03-05T08:00:00Z' })], false)
    expect(thread.map((i) => i.key)).toEqual(['original', 'before', 'forward-0', 'after'])
  })

  it('shows one distribution to several people as one message, and who has not answered', () => {
    const task = aTask({ state: 'waiting', waitingReason: 'Distribuit către …', distributions: [copy('c1', dan, 'completed'), copy('c2', maria)] })
    const given = (taskId: string, recipient: string) => aMessage({ kind: 'distributed', text: 'Vă rog', related: { taskId, recipient } })
    const thread = [given('c1', 'Dan Rus'), given('c2', 'Maria Ionescu')]
    expect(messagesOf(task, thread)[1].to).toEqual([{ name: 'Dan Rus' }, { name: 'Maria Ionescu' }])
    expect(eventsOf(task, thread).at(-1)?.what).toBe('Așteaptă răspunsul de la Maria Ionescu.')
  })

  it('lets only the last answer of a person be sent back', () => {
    const task = aTask({ distributions: [copy('c1', dan, 'completed')] })
    const answer = (id: string, at: string) => aMessage({ id, at, kind: 'answered', author: dan, related: { taskId: 'c1', recipient: 'Dan Rus' } })
    const thread = [answer('old', '2026-03-03T08:00:00Z'), answer('new', '2026-03-04T08:00:00Z')]
    const back = (canSendBack: boolean) => messagesOf(task, thread, canSendBack).filter((m) => m.sendBack).map((m) => m.key)
    expect(back(true)).toEqual(['new'])
    expect(back(false)).toEqual([])
  })

  it('addresses what the holder of a copy writes to whoever distributed it', () => {
    const task = aTask({ access: 'assignee', assignee: dan, distributedFrom: { id: 't0', title: 'Ofertă' } })
    const [, answer] = messagesOf(task, [aMessage({ kind: 'answered', author: dan, related: { taskId: 't1', recipient: 'Dan Rus' } })])
    expect(answer.to).toEqual([{ id: ana.id, name: ana.displayName }])
  })

  it('folds all but the last two messages, never one that can be sent back', () => {
    const task = aTask({ distributions: [copy('c1', dan, 'completed')] })
    const notes = ['n1', 'n2', 'n3'].map((id, i) => aMessage({ id, at: `2026-03-0${i + 4}T08:00:00Z` }))
    const answer = aMessage({ id: 'answer', kind: 'answered', author: dan, related: { taskId: 'c1', recipient: 'Dan Rus' } })
    expect([...foldedKeys(buildThread(task, [answer, ...notes], true))]).toEqual(['n1'])
  })
})
