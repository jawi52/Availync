const BASE_URL = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/$/, '');

let cachedCsrfToken = null;
let csrfPromise = null;

export class ApiError extends Error {
  constructor(status, message, data = null) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.data = data;
  }
}

export function clearCsrfToken() {
  cachedCsrfToken = null;
}

async function fetchCsrfToken() {
  if (cachedCsrfToken) return cachedCsrfToken;
  if (!csrfPromise) {
    csrfPromise = fetch(`${BASE_URL}/api/auth/csrf`, {
      method: 'GET',
      credentials: 'include',
    })
      .then(async (res) => {
        if (!res.ok) return null;
        const data = await res.json().catch(() => null);
        cachedCsrfToken = data?.requestToken || null;
        return cachedCsrfToken;
      })
      .catch(() => null)
      .finally(() => {
        csrfPromise = null;
      });
  }
  return csrfPromise;
}

function extractErrorMessage(data, status) {
  if (!data) {
    if (status === 401) return 'Please log in to continue.';
    if (status === 403) return 'You do not have permission to perform this action.';
    if (status === 404) return 'The requested resource was not found.';
    if (status === 503) return 'Service is temporarily unavailable. Please try again shortly.';
    if (status >= 500) return 'The server encountered an unexpected error.';
    return `Request failed (${status}).`;
  }
  if (typeof data === 'string') return data;
  if (Array.isArray(data.errors) && data.errors.length > 0) {
    return data.errors.join(' ');
  }
  if (data.errors && typeof data.errors === 'object') {
    const first = Object.values(data.errors).flat()[0];
    if (first) return String(first);
  }
  return data.message || data.detail || data.error || data.title || `Request failed (${status}).`;
}

function isAntiforgeryFailure(data) {
  if (!data) return false;
  const text = typeof data === 'string'
    ? data
    : [data.title, data.detail, data.error, data.message].filter(Boolean).join(' ');
  return /antiforgery|xsrf|csrf|verification token/i.test(text);
}

export async function apiRequest(path, options = {}, _retriedCsrf = false) {
  const method = (options.method || 'GET').toUpperCase();
  const isUnsafe = !['GET', 'HEAD', 'OPTIONS'].includes(method);
  const headers = new Headers(options.headers || {});

  if (options.body !== undefined && !(options.body instanceof FormData) && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  if (isUnsafe && !options.skipCsrf) {
    const token = await fetchCsrfToken();
    if (token) {
      headers.set('X-XSRF-TOKEN', token);
    }
  }

  const response = await fetch(`${BASE_URL}${path}`, {
    ...options,
    method,
    headers,
    credentials: 'include',
    body:
      options.body !== undefined &&
      typeof options.body !== 'string' &&
      !(options.body instanceof FormData)
        ? JSON.stringify(options.body)
        : options.body,
  });

  if (response.status === 400 && isUnsafe && !options.skipCsrf && !_retriedCsrf) {
    const peekText = await response.clone().text().catch(() => '');
    let peekData = peekText;
    try {
      peekData = JSON.parse(peekText);
    } catch {
      // keep raw text
    }
    if (isAntiforgeryFailure(peekData)) {
      clearCsrfToken();
      const freshToken = await fetchCsrfToken();
      if (freshToken) {
        return apiRequest(path, options, true);
      }
    }
  }

  if (response.status === 204) {
    return null;
  }

  const contentType = response.headers.get('content-type') || '';
  const isJson = contentType.includes('application/json') || contentType.includes('application/problem+json');
  const data = isJson ? await response.json().catch(() => null) : await response.text().catch(() => null);

  if (!response.ok) {
    throw new ApiError(response.status, extractErrorMessage(data, response.status), data);
  }

  return data;
}

export const api = {
  get: (path, options) => apiRequest(path, { ...options, method: 'GET' }),
  post: (path, body, options) => apiRequest(path, { ...options, method: 'POST', body }),
  put: (path, body, options) => apiRequest(path, { ...options, method: 'PUT', body }),
  patch: (path, body, options) => apiRequest(path, { ...options, method: 'PATCH', body }),
  delete: (path, options) => apiRequest(path, { ...options, method: 'DELETE' }),
};
