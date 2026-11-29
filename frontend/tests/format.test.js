import test from 'node:test'
import assert from 'node:assert/strict'
import { unwrap, money, dateTime, toUtcSecond } from '../src/lib/format.js'
import { friendlyError } from '../src/lib/errors.js'

test('unwrap accepts arrays and paginated API responses', () => {
  assert.deepEqual(unwrap([1, 2]), [1, 2])
  assert.deepEqual(unwrap({ items: [3] }), [3])
  assert.deepEqual(unwrap({ results: [4] }), [4])
  assert.deepEqual(unwrap(null), [])
})

test('money handles negotiated PKR amounts and quote pricing', () => {
  assert.match(money(2500), /2,500/)
  assert.equal(money(null), 'Quote required')
})

test('dateTime renders in Pakistan time and handles missing or invalid values', () => {
  assert.match(dateTime('2026-11-29T07:00:00Z'), /Nov/)
  assert.equal(dateTime(null), 'Not scheduled')
  assert.equal(dateTime('not-a-date'), 'Date unavailable')
})

test('toUtcSecond converts Pakistan local time to whole-second UTC', () => {
  assert.equal(toUtcSecond('2026-12-01T10:00:00'), '2026-12-01T05:00:00Z')
  assert.equal(toUtcSecond(''), null)
  assert.throws(() => toUtcSecond('not-a-date'), TypeError)
})

test('friendly API errors explain common failures without leaking server internals', () => {
  assert.match(friendlyError(401), /session has expired/i)
  assert.match(friendlyError(403), /permission/i)
  assert.match(friendlyError(404), /could not find/i)
  assert.equal(friendlyError(400, { message: 'A clear validation message.' }), 'A clear validation message.')
  assert.match(friendlyError(500, { detail: 'SQL stack trace' }), /having trouble/i)
})
