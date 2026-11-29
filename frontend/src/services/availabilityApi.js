import { api } from './apiClient.js';

export const availabilityApi = {
  getRules: () => api.get('/api/provider/availability/rules'),
  saveRules: (rules) => api.put('/api/provider/availability/rules', { rules }),
  getExceptions: (fromUtc, toUtc) => {
    const params = new URLSearchParams();
    if (fromUtc && toUtc) {
      params.set('from', fromUtc);
      params.set('to', toUtc);
    }
    const qs = params.toString();
    return api.get(`/api/provider/availability/exceptions${qs ? `?${qs}` : ''}`);
  },
  createException: (payload) => api.post('/api/provider/availability/exceptions', payload),
  deleteException: (exceptionId) => api.delete(`/api/provider/availability/exceptions/${exceptionId}`),
  getPreview: (fromUtc, toUtc) => {
    const params = new URLSearchParams({ from: fromUtc, to: toUtc });
    return api.get(`/api/provider/availability/preview?${params.toString()}`);
  },
};
