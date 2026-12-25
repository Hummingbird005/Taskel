import { describe, expect, it } from 'vitest'
import type { TaskItem } from '../api/tasks'
import { ana, aTask, dan, sales } from '../testing/tasks'
import { groupTasks, isDelegated, isMine, matchesSearch, projectCounts, sourceOf, tagCounts, tasksInView, type View } from './taskViews'

const TODAY = '2026-03-31'
const ids = (tasks: TaskItem[]) => tasks.map((t) => t.id)
const due = (id: string, dueDate: string | null, more: Partial<TaskItem> = {}) => aTask({ id, dueDate, ...more })

describe('whose a task is', () => {
  it.each<[string, Partial<TaskItem>, boolean, boolean]>([
    ['their own', {}, true, false],
    ['given to someone else', { assignee: dan }, false, true],
    ['given to a group', { group: sales }, false, true],
    ['received', { access: 'assignee', createdBy: dan, assignee: ana }, true, false],
    ['waiting on their group', { access: 'group', createdBy: dan, group: sales }, false, false],
    ['passed on', { access: 'viewer', createdBy: dan, assignee: dan }, false, false],
  ])('%s', (_, changes, mine, delegated) => {
    expect(isMine(aTask(changes))).toBe(mine)
    expect(isDelegated(aTask(changes))).toBe(delegated)
  })
})

describe('views by date', () => {
  const tasks = [
    due('late', '2026-03-30'),
    due('today', TODAY),
    due('next', '2026-04-01'),
    due('none', null),
    due('done', '2026-03-30', { isCompleted: true }),
  ]

  it.each<[View['kind'], string[]]>([
    ['overdue', ['late']],
    ['today', ['today']],
    ['upcoming', ['next']],
    ['completed', ['done']],
    ['all', ['late', 'today', 'next', 'none', 'done']],
    ['team', []],
  ])('%s', (kind, expected) => {
    expect(ids(tasksInView(tasks, { kind } as View, TODAY))).toEqual(expected)
  })
})

describe('grouping', () => {
  it('by due date, across the end of a month, completed last', () => {
    const groups = groupTasks(
      [due('done', TODAY, { isCompleted: true }), due('none', null), due('later', '2026-04-02'), due('tomorrow', '2026-04-01'), due('today', TODAY), due('late', '2026-03-01')],
      'dueDate',
      TODAY,
    )
    expect(groups.map((g) => [g.key, ids(g.tasks)])).toEqual([
      ['overdue', ['late']], ['today', ['today']], ['tomorrow', ['tomorrow']], ['later', ['later']], ['none', ['none']], ['completed', ['done']],
    ])
  })

  it('orders a day by level, then by priority', () => {
    const [group] = groupTasks(
      [
        due('second', TODAY, { priorityLevel: 2, priority: 'high' }), due('low', TODAY, { priority: 'low' }),
        due('high', TODAY, { priority: 'high' }), due('first', TODAY, { priorityLevel: 1, priority: 'low' }),
      ],
      'dueDate',
      TODAY,
    )
    expect(ids(group.tasks)).toEqual(['first', 'second', 'high', 'low'])
  })

  it('by priority, those without a date last', () => {
    const groups = groupTasks([due('a', null, { priority: 'high' }), due('b', TODAY, { priority: 'high' }), due('c', TODAY, { priority: 'low' })], 'priority', TODAY)
    expect(groups.map((g) => [g.key, ids(g.tasks)])).toEqual([['high', ['b', 'a']], ['low', ['c']]])
  })

  it('needs no divider for a single section, and leaves the list given as it was', () => {
    const tasks = [due('b', '2026-04-20'), due('a', '2026-04-10')]
    expect(groupTasks(tasks, 'dueDate', TODAY)).toMatchObject([{ key: 'later', label: null }])
    expect(ids(tasks)).toEqual(['b', 'a'])
    expect(groupTasks([], 'dueDate', TODAY)).toEqual([])
  })
})

describe('searching', () => {
  const task = aTask({ title: 'Ofertă', description: 'Preț nou', tags: ['client'], assignee: dan, group: sales, sourceEmailAddress: 'x@example.com' })
  it.each(['ofertă', ' PREȚ ', 'client', 'dan rus', 'vânz', 'example.com', 'Ana', ''])('finds %j', (query) => {
    expect(matchesSearch(task, query)).toBe(true)
  })
  it('does not find what is not there', () => expect(matchesSearch(task, 'factură')).toBe(false))
})

describe('the menu', () => {
  it('counts the open tasks of each label, and keeps labels with none', () => {
    const tasks = [aTask({ tags: ['b', 'a'] }), aTask({ tags: ['a'] }), aTask({ tags: ['c'], isCompleted: true })]
    expect(tagCounts(tasks)).toEqual([{ tag: 'a', open: 2 }, { tag: 'b', open: 1 }, { tag: 'c', open: 0 }])
  })

  it('counts their own open tasks in each project', () => {
    const p1 = { id: 'p1', name: 'Zeta' }
    const project = p1 as TaskItem['project']
    expect(projectCounts([p1, { id: 'p2', name: 'Alfa' }], [aTask({ project }), aTask({ project, isCompleted: true })])).toEqual([
      { id: 'p2', name: 'Alfa', open: 0 },
      { id: 'p1', name: 'Zeta', open: 1 },
    ])
  })

  it('takes each view from its own list', () => {
    const list = (id: string) => [aTask({ id })]
    const lists = { mine: list('mine'), delegated: list('delegated'), claimable: list('claimable'), forwarded: list('forwarded'), project: list('project') }
    const from = (view: View) => ids(sourceOf(view, lists))[0]
    expect(from({ kind: 'delegated' })).toBe('delegated')
    expect(from({ kind: 'claimable' })).toBe('claimable')
    expect(from({ kind: 'forwarded' })).toBe('forwarded')
    expect(from({ kind: 'project', id: 'p', name: 'P' })).toBe('project')
    expect(from({ kind: 'today' })).toBe('mine')
  })
})
