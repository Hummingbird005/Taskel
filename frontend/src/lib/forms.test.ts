import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client'
import { aTask, ana, dan } from '../testing/tasks'
import { reassignError } from './reassign'
import { rescheduleError } from './reschedule'
import { canDistribute, stateChangeProblem } from './taskStates'
import { LIMITS, validateDirectoryUsername, validateDueDate, validateEmail, validateNotes, validatePassword, validateTags, validateTitle } from './validation'

describe('what the forms check, as the API does', () => {
  it.each(['ana@firma.ro', ' ana.pop+x@mail.firma.ro '])('takes the address %j', (v) => expect(validateEmail(v)).toBeNull())
  it.each(['', 'ana', 'ana@firma', 'Ana <ana@firma.ro>', 'a@b.ro,c@d.ro'])('refuses the address %j', (v) => expect(validateEmail(v)).not.toBeNull())

  it.each(['ion.popescu', 'FIRMA\\ion.popescu', 'ion.popescu@firma.ro'])('takes the user name %j', (v) => expect(validateDirectoryUsername(v)).toBeNull())
  it.each(['', 'ion popescu', 'a\\b\\c', '*)(uid=*'])('refuses the user name %j', (v) => expect(validateDirectoryUsername(v)).not.toBeNull())

  it('measures at the limit and past it', () => {
    expect(validateTitle('x'.repeat(LIMITS.title))).toBeNull()
    expect(validateTitle('x'.repeat(LIMITS.title + 1))).not.toBeNull()
    expect(validateTags(Array(LIMITS.tags).fill('a'))).toBeNull()
    expect(validateTags(Array(LIMITS.tags + 1).fill('a'))).not.toBeNull()
    expect(validateTags(['x'.repeat(LIMITS.tagLength + 1)])).not.toBeNull()
  })

  it('refuses invisible characters, but keeps the lines of a note', () => {
    expect(validateTitle('a\nb')).not.toBeNull()
    expect(validateTitle('a\u0007b')).not.toBeNull()
    expect(validateNotes('a\r\n\tb')).toBeNull()
    expect(validateNotes('a\u0000b')).not.toBeNull()
  })

  it('asks for a long password only for a new one', () => {
    expect(validatePassword('scurt', false)).toBeNull()
    expect(validatePassword('scurt', true)).not.toBeNull()
    expect(validatePassword(' '.repeat(10), true)).not.toBeNull()
  })

  it('takes a due date that exists, between 2000 and 2100', () => {
    expect(validateDueDate('')).toBeNull()
    expect(validateDueDate('2028-02-29')).toBeNull()
    expect(validateDueDate('2026-13-01')).not.toBeNull()
    expect(validateDueDate('1999-12-31')).not.toBeNull()
  })
})

describe('what a task asks for before it moves on', () => {
  const email = aTask({ sourceEmailAddress: 'x@client.ro', replyTo: 'x@client.ro' })
  it('a reason to wait, and an answer when someone waits for one', () => {
    expect(stateChangeProblem(aTask(), 'waiting', '')).not.toBeNull()
    expect(stateChangeProblem(aTask(), 'completed', '')).toBeNull()
    expect(stateChangeProblem(email, 'completed', '')).toContain('x@client.ro')
    expect(stateChangeProblem(email, 'completed', 'Gata.')).toBeNull()
    expect(stateChangeProblem(aTask({ answersTo: ana }), 'completed', '')).toContain('Ana Pop')
  })

  it('is distributed by whoever answers for it, while open', () => {
    expect(canDistribute(aTask())).toBe(true)
    expect(canDistribute(aTask({ assignee: dan }))).toBe(false)
    expect(canDistribute(aTask({ access: 'assignee', assignee: ana }))).toBe(true)
    expect(canDistribute(aTask({ state: 'completed' }))).toBe(false)
  })
})

describe('why a manager\'s change was refused', () => {
  const project = { id: 'p', name: 'Lansare' } as NonNullable<ReturnType<typeof aTask>['project']>
  const tasks = [aTask({ id: 'a', title: 'A', project }), aTask({ id: 'b', title: 'B' })]
  const refused = (errors: Record<string, string[]>) => reassignError(new ApiError(400, 'x', null, errors), tasks, 'Dan Rus')

  it('names the tasks that hold it back', () => {
    expect(refused({ OutsideProject: ['a'] })).toContain('„A” e în proiectul „Lansare”, din care Dan Rus nu face parte. Niciun task nu a fost dat.')
    expect(refused({ WaitingForAnswers: ['b'] })).toContain('„B”: așteaptă răspunsurile')
    expect(refused({ AssigneeId: ['This person is on leave, and their substitute already has some of these tasks.'] })).toContain('în concediu')
  })

  it('tells a full day from a task changed by someone else', () => {
    expect(rescheduleError(new ApiError(409, 'x'))).toContain('nivelul 20')
    expect(rescheduleError(new ApiError(409, 'x', null, {}, 'changed-meanwhile'))).toContain('s-a schimbat între timp')
  })
})
