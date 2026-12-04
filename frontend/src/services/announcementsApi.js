import { api } from './apiClient.js';

export const announcementsApi = {
  getAll: (page = 1, pageSize = 20) =>
    api.get(`/api/admin/announcements?page=${page}&pageSize=${pageSize}`),
  createDraft: (payload) => api.post('/api/admin/announcements', payload),
  updateDraft: (id, payload) => api.put(`/api/admin/announcements/${id}`, payload),
  publish: (id) => api.post(`/api/admin/announcements/${id}/publish`, {}),
  deactivate: (id) => api.post(`/api/admin/announcements/${id}/deactivate`, {}),
  cancel: (id) => api.post(`/api/admin/announcements/${id}/cancel`, {}),
  getAuditLogs: (page = 1, pageSize = 30) =>
    api.get(`/api/admin/audit-logs?page=${page}&pageSize=${pageSize}`),
};
