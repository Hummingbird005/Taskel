import { defineConfig } from 'vitest/config'

// The users' time zone. It is ahead of UTC, so the tests catch a day taken from the UTC clock.
process.env.TZ = 'Europe/Bucharest'

// Tests of the logic in src/lib and src/api, without a page: components are checked in a browser.
export default defineConfig({
  test: { include: ['src/**/*.test.ts'], restoreMocks: true, unstubGlobals: true },
})
