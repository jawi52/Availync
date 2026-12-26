import { api } from './apiClient.js';

export const messagingApi = {
  getConversations: (page = 1, pageSize = 20, role = '') => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (role) params.set('role', role);
    return api.get(`/api/conversations?${params.toString()}`);
  },
  getUnreadCount: (role = '') => {
    const params = role ? `?role=${encodeURIComponent(role)}` : '';
    return api.get(`/api/conversations/unread-count${params}`);
  },
  getConversation: (id) => api.get(`/api/conversations/${id}`),
  getMessages: (id, page = 1, pageSize = 50) =>
    api.get(`/api/conversations/${id}/messages?page=${page}&pageSize=${pageSize}`),
  sendMessage: (id, content) =>
    api.post(`/api/conversations/${id}/messages`, { content }),
  markRead: (id) => api.post(`/api/conversations/${id}/read`, {}),
  reportConversation: (id, reason) =>
    api.post(`/api/conversations/${id}/report`, { reason }),
};
