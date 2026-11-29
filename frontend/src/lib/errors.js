export function friendlyError(status, payload) {
  const raw = payload?.detail || payload?.message || payload?.error || payload?.title
  if (status === 400) return raw || 'Some information is missing or invalid. Please review the form.'
  if (status === 401) return 'Your session has expired. Sign in again to continue.'
  if (status === 403) return 'You do not have permission to do that with this account.'
  if (status === 404) return 'We could not find that item. It may have been removed.'
  if (status === 409) return raw || 'This action conflicts with a recent change. Refresh and try again.'
  if (status === 429) return 'You are doing that a little too quickly. Please wait a moment.'
  if (status >= 500) return 'Availync is having trouble completing that request. Please try again shortly.'
  return raw || 'Something went wrong. Please try again.'
}
