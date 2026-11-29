export function unwrap(value) {
  return Array.isArray(value) ? value : value?.items || value?.results || []
}

export function money(value) {
  if (value == null) return 'Quote required'
  return new Intl.NumberFormat('en-PK', { style: 'currency', currency: 'PKR', maximumFractionDigits: 0 }).format(value)
}

export function dateTime(value) {
  if (!value) return 'Not scheduled'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return 'Date unavailable'
  return new Intl.DateTimeFormat('en-PK', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Karachi' }).format(date)
}

export function toUtcSecond(localDateTime, offset = '+05:00') {
  if (!localDateTime) return null
  const date = new Date(`${localDateTime}${offset}`)
  if (Number.isNaN(date.getTime())) throw new TypeError('A valid date and time is required.')
  return date.toISOString().replace(/\.\d{3}Z$/, 'Z')
}
