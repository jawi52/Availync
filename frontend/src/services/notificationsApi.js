import { api } from './apiClient.js';

export const notificationsApi = {
  getNotifications: ({ unreadOnly = null, eventType = '', page = 1, pageSize = 20 } = {}) => {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (unreadOnly !== null && unreadOnly !== undefined) {
      params.set('unreadOnly', String(unreadOnly));
    }
    if (eventType) {
      params.set('eventType', eventType);
    }
    return api.get(`/api/notifications?${params.toString()}`);
  },
  getUnreadCount: () => api.get('/api/notifications/unread-count'),
  markAsRead: (id) => api.patch(`/api/notifications/${id}/read`, {}),
  markAllAsRead: () => api.patch('/api/notifications/read-all', {}),
  deleteNotification: (id) => api.delete(`/api/notifications/${id}`),
  clearAll: () => api.delete('/api/notifications'),
  getPreferences: () => api.get('/api/notifications/preferences'),
  updatePreferences: (payload) => api.put('/api/notifications/preferences', payload),
};
