import { createHash } from 'node:crypto'
import { resolve } from 'node:path'
import { defineConfig, type Plugin } from 'vite'
import react from '@vitejs/plugin-react'

/**
 * Gives the built application pages (index.html and admin.html) a content security policy: it runs only its own scripts (the inline one by its
 * hash) and loads only from its own server and the API's. In the page rather than a header, so it holds whatever web
 * server is used. Who may show the page in a frame can only be said in a header: see the installation guides.
 * Not for outlook.html: Office.js loads parts of itself from Microsoft addresses that change.
 */
function contentPolicy(): Plugin {
  let api = ''
  return {
    name: 'taskel-content-policy',
    apply: 'build',
    configResolved(config) {
      // The API's own address, when it is not on this server (see .env.example).
      const base: string = config.env.VITE_API_BASE_URL ?? ''
      api = /^https?:/.test(base) ? ` ${new URL(base).origin}` : ''
    },
    transformIndexHtml: {
      order: 'post',
      handler(html, { path }) {
        if (path === '/outlook.html') return
        const inline = [...html.matchAll(/<script>([\s\S]*?)<\/script>/g)].map(
          ([, code]) => `'sha256-${createHash('sha256').update(code).digest('base64')}'`,
        )
        const policy = [
          "default-src 'self'",
          `script-src 'self' ${inline.join(' ')}`,
          `connect-src 'self'${api}`,
          `img-src 'self' blob: data:${api}`,
          // A PDF is shown from memory, by the browser's own viewer.
          'frame-src blob:',
          "object-src 'none'",
          "base-uri 'none'",
          "form-action 'self'",
        ].join('; ')
        // First in the page: a policy does not cover what comes before it.
        return html.replace(/(<meta charset="UTF-8" \/>)/i, `$1\n    <meta http-equiv="Content-Security-Policy" content="${policy}" />`)
      },
    },
  }
}

// In development, /api requests are proxied to the ASP.NET Core backend.
// Three pages: the application, its administration (admin.html), and the Outlook add-in's pane (outlook.html).
export default defineConfig({
  plugins: [react(), contentPolicy()],
  build: {
    rollupOptions: {
      input: {
        main: resolve(import.meta.dirname, 'index.html'),
        admin: resolve(import.meta.dirname, 'admin.html'),
        outlook: resolve(import.meta.dirname, 'outlook.html'),
      },
    },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: process.env.VITE_API_PROXY_TARGET ?? 'http://localhost:5000',
        changeOrigin: true,
      },
    },
  },
})
