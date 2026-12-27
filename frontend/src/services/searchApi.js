import { api } from './apiClient.js';

export const searchApi = {
  autocomplete: (q, type = 'category', categoryId = null, limit = 8) => {
    const params = new URLSearchParams({ q: q || '', type, limit: String(limit) });
    if (categoryId) params.set('categoryId', String(categoryId));
    return api.get(`/api/search/autocomplete?${params.toString()}`);
  },
  search: (query) => api.post('/api/search', query, { skipCsrf: true }),
  searchRelaxed: (query, acceptedRelaxations) =>
    api.post('/api/search/relaxed', { query, acceptedRelaxations }, { skipCsrf: true }),
  describeProblem: (description) => api.post('/api/search/describe', { description }, { skipCsrf: true }),
  getEngineHealth: () => api.get('/api/search/engine/health'),
  getIndexedProviders: () => api.get('/api/search/engine/indexed-providers'),
  rebuildEngine: () => api.post('/api/search/engine/rebuild', {}),
  buildTeam: (payload) => api.post('/api/team-builder', payload),
};
