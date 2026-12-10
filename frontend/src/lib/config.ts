declare global {
  interface Window {
    __APP_CONFIG__?: { API_BASE_URL?: string }
  }
}

/** Backend base URL: runtime config.js > VITE_API_BASE_URL (build time) > http://localhost:8080 */
export const API_BASE_URL: string = (
  window.__APP_CONFIG__?.API_BASE_URL ||
  (import.meta.env.VITE_API_BASE_URL as string | undefined) ||
  'http://localhost:8080'
).replace(/\/+$/, '')
