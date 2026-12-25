import { afterEach, describe, expect, it, vi } from 'vitest'
import { changedMeanwhile, problem, serve } from '../testing/tasks'
import { ApiError, request } from './client'

const failure = (path = '/x') => request(path).then(() => { throw new Error('It should have failed.') }, (err: unknown) => err as ApiError)

describe('request', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('gives what the server answered, and nothing for an empty answer', async () => {
    serve(({ path }) => (path === '/one' ? [200, { id: 1 }] : [204]))
    expect(await request('/one')).toEqual({ id: 1 })
    expect(await request('/none')).toBeUndefined()
  })

  it('keeps what a refusal says, by field too', async () => {
    serve(() => problem(400, 'Invalid', { errors: { Title: ['Too long.'], Tags: ['Too many.'] } }))
    const err = await failure()
    expect(err).toBeInstanceOf(ApiError)
    expect(err.status).toBe(400)
    expect(err.message).toBe('Too long. Too many.')
    expect(err.fieldErrors.Title).toEqual(['Too long.'])
  })

  it('tells a task changed by someone else from the other conflicts', async () => {
    serve(({ path }) => (path === '/changed' ? changedMeanwhile : problem(409, 'Full')))
    expect((await failure('/changed')).changedMeanwhile).toBe(true)
    expect((await failure('/full')).changedMeanwhile).toBe(false)
  })

  it('still fails properly when the answer is not JSON', async () => {
    vi.stubGlobal('fetch', async () => new Response('<html>Bad gateway</html>', { status: 502 }))
    const err = await failure()
    expect(err).toBeInstanceOf(ApiError)
    expect(err.status).toBe(502)
  })
})
