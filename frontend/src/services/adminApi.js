import { api } from './apiClient.js';

export const adminApi = {
  getUsers: ({ page = 1, pageSize = 20, search = '', isActive = null, emailConfirmed = null } = {}) => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (search) params.set('search', search);
    if (isActive !== null && isActive !== '') params.set('isActive', String(isActive));
    if (emailConfirmed !== null && emailConfirmed !== '') params.set('emailConfirmed', String(emailConfirmed));
    return api.get(`/api/admin/users?${params.toString()}`);
  },
  deactivateUser: (id) => api.post(`/api/admin/users/${id}/deactivate`, {}),
  reactivateUser: (id) => api.post(`/api/admin/users/${id}/reactivate`, {}),
  updateUserRole: (id, role, assign) => api.post(`/api/admin/users/${id}/roles`, { role, assign }),
  getAuditLogs: (page = 1, pageSize = 30) => api.get(`/api/admin/audit-logs?page=${page}&pageSize=${pageSize}`),
  getAiStatus: () => api.get('/api/admin/ai/status'),
  updateAiConfig: (payload) => api.post('/api/admin/ai/config', payload),
  getReviews: ({ page = 1, pageSize = 20, visibility = '', search = '' } = {}) => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (visibility) params.set('visibility', visibility);
    if (search) params.set('search', search);
    return api.get(`/api/admin/reviews?${params.toString()}`);
  },
  setReviewVisibility: (reviewId, visible) => api.patch(`/api/admin/reviews/${reviewId}/visibility`, { visible }),
};
