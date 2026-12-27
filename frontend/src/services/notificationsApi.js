import { api } from './apiClient.js';

export const notificationsApi = {
  getNotifications: ({ unreadOnly = null, eventType = '', page = 1, pageSize = 20, role = '' } = {}) => {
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
    if (role) {
      params.set('role', role);
    }
    return api.get(`/api/notifications?${params.toString()}`);
  },
  getUnreadCount: (role = '') => {
    const params = role ? `?role=${encodeURIComponent(role)}` : '';
    return api.get(`/api/notifications/unread-count${params}`);
  },
  markAsRead: (id) => api.patch(`/api/notifications/${id}/read`, {}),
  markAllAsRead: (role = '') => {
    const params = role ? `?role=${encodeURIComponent(role)}` : '';
    return api.patch(`/api/notifications/read-all${params}`, {});
  },
  deleteNotification: (id) => api.delete(`/api/notifications/${id}`),
  clearAll: (role = '') => {
    const params = role ? `?role=${encodeURIComponent(role)}` : '';
    return api.delete(`/api/notifications${params}`);
  },
  getPreferences: () => api.get('/api/notifications/preferences'),
  updatePreferences: (payload) => api.put('/api/notifications/preferences', payload),
};
