import test from 'node:test'
import assert from 'node:assert/strict'
import { get, post } from '../src/lib/api.js'

function jsonResponse(status, payload) {
  return {
    ok: status >= 200 && status < 300,
    status,
    headers: { get: () => 'application/json' },
    json: async () => payload,
  }
}

test('API GET includes browser credentials', async () => {
  const originalFetch = globalThis.fetch
  let observed
  globalThis.fetch = async (url, options) => {
    observed = { url, options }
    return jsonResponse(200, { healthy: true })
  }
  try {
    const result = await get('/api/health/db')
    assert.deepEqual(result, { healthy: true })
    assert.equal(observed.options.credentials, 'include')
    assert.equal(observed.options.method, 'GET')
  } finally {
    globalThis.fetch = originalFetch
  }
})

test('API mutation fetches a CSRF token and sends its configured header', async () => {
  const originalFetch = globalThis.fetch
  const calls = []
  globalThis.fetch = async (url, options) => {
    calls.push({ url, options })
    if (url.endsWith('/api/auth/csrf')) return jsonResponse(200, { requestToken: 'csrf-test-token', headerName: 'X-XSRF-TOKEN' })
    return jsonResponse(201, { saved: true })
  }
  try {
    const result = await post('/api/example', { value: 7 })
    assert.deepEqual(result, { saved: true })
    assert.equal(calls.length, 2)
    assert.equal(calls[0].options.credentials, 'include')
    assert.equal(calls[1].options.headers.get('X-XSRF-TOKEN'), 'csrf-test-token')
    assert.equal(calls[1].options.credentials, 'include')
  } finally {
    globalThis.fetch = originalFetch
  }
})
