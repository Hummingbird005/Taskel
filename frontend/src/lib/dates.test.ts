import { afterEach, describe, expect, it, vi } from 'vitest'
import { addDaysIso, daysBetween, formatRange, mondayOf, todayIso } from './dates'
import { inboxTime } from './inbox'

describe('dates', () => {
  afterEach(() => vi.useRealTimers())

  it('takes today from the user\'s clock, also while it is still yesterday in UTC', () => {
    vi.useFakeTimers({ now: new Date('2026-07-14T22:30:00Z') })
    expect(todayIso()).toBe('2026-07-15')
  })

  it('counts days over month ends, leap years and clock changes', () => {
    expect(addDaysIso('2026-12-31', 1)).toBe('2027-01-01')
    expect(addDaysIso('2028-02-28', 1)).toBe('2028-02-29')
    // The clocks change on 29 March and 25 October 2026.
    expect(addDaysIso('2026-03-28', 2)).toBe('2026-03-30')
    expect(daysBetween('2026-03-28', '2026-03-30')).toBe(2)
    expect(daysBetween('2026-10-24', '2026-10-26')).toBe(2)
  })

  it('starts the week on Monday', () => {
    expect(mondayOf('2026-03-02')).toBe('2026-03-02')
    expect(mondayOf('2026-03-08')).toBe('2026-03-02')
  })

  it('writes an interval once, not twice, for the same day or month', () => {
    vi.useFakeTimers({ now: new Date('2026-06-01T09:00:00Z') })
    expect(formatRange('2026-11-12', '2026-11-12')).toBe('12 nov.')
    expect(formatRange('2026-11-12', '2026-11-15')).toBe('12–15 nov.')
    expect(formatRange('2026-11-28', '2026-12-03')).toBe('28 nov. – 3 dec.')
  })
})

describe('the time of a row in the inbox', () => {
  const now = new Date('2026-03-04T10:00:00Z') // a Wednesday
  it.each([
    ['2026-03-04T07:05:00Z', '09:05'],
    // Before midnight in UTC, but already today in Romania.
    ['2026-03-03T22:30:00Z', '00:30'],
    ['2026-03-03T12:00:00Z', 'ieri'],
    ['2026-03-02T12:00:00Z', 'Lun'],
    ['2026-02-10T12:00:00Z', '10 feb.'],
    ['2025-02-10T12:00:00Z', '10 feb. 2025'],
  ])('%s is %s', (at, text) => expect(inboxTime(at, now)).toBe(text))
})
