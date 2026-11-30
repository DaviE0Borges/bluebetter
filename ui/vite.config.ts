import react from '@vitejs/plugin-react'
import type { Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

// Build only: in development Vite needs to inject scripts into the page.
const CONTENT_SECURITY_POLICY =
  "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:"

const contentSecurityPolicy: Plugin = {
  name: 'content-security-policy',
  apply: 'build',
  transformIndexHtml: () => [
    {
      tag: 'meta',
      attrs: { 'http-equiv': 'Content-Security-Policy', content: CONTENT_SECURITY_POLICY },
      injectTo: 'head-prepend',
    },
  ],
}

export default defineConfig({
  base: './',
  build: {
    // Browsers with native light-dark(): the converted version is stuck on the build-time theme.
    cssTarget: ['chrome123', 'safari17.5'],
  },
  plugins: [react(), contentSecurityPolicy],
  test: { environment: 'jsdom', globals: true },
})
