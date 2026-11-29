import { unwrap, money, dateTime } from './format.js'
import { friendlyError } from './errors.js'

const API_BASE = (import.meta.env?.VITE_API_BASE_URL || '').replace(/\/$/, '')
let csrf = null
let csrfHeader = 'RequestVerificationToken'

export class ApiError extends Error {
  constructor(message, status, details) { super(message); this.name = 'ApiError'; this.status = status; this.details = details }
}

async function ensureCsrf() {
  if (csrf) return
  const response = await fetch(`${API_BASE}/api/auth/csrf`, { credentials: 'include' })
  if (!response.ok) throw new ApiError('We could not prepare a secure session. Please refresh and try again.', response.status)
  const data = await response.json()
  csrf = data.requestToken
  csrfHeader = data.headerName || csrfHeader
}



export async function api(path, options = {}) {
  const method = (options.method || 'GET').toUpperCase()
  const headers = new Headers(options.headers || {})
  if (options.body && !(options.body instanceof FormData)) headers.set('Content-Type', 'application/json')
  if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
    await ensureCsrf()
    headers.set(csrfHeader, csrf)
  }
  let response
  try {
    response = await fetch(`${API_BASE}${path}`, { ...options, method, headers, credentials: 'include' })
  } catch {
    throw new ApiError('We could not reach Availync. Check your connection and try again.', 0)
  }
  if (response.status === 204) return null
  const type = response.headers.get('content-type') || ''
  const payload = type.includes('json') ? await response.json().catch(() => null) : await response.text().catch(() => '')
  if (!response.ok) {
    if (response.status === 401) csrf = null
    throw new ApiError(friendlyError(response.status, payload), response.status, payload)
  }
  return payload
}

export const get = (path) => api(path)
export const post = (path, body = {}) => api(path, { method: 'POST', body: JSON.stringify(body) })
export const put = (path, body) => api(path, { method: 'PUT', body: JSON.stringify(body) })
export const patch = (path, body) => api(path, { method: 'PATCH', body: JSON.stringify(body) })
export const del = (path) => api(path, { method: 'DELETE' })
export const googleSignIn = (returnOrigin) => { window.location.assign(`${API_BASE}/api/auth/google/start?returnOrigin=${encodeURIComponent(returnOrigin)}`) }
export const logout = () => post('/api/auth/logout')
export { unwrap, money, dateTime }
