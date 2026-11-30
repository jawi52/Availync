import { api } from './apiClient.js';

export const messagingApi = {
  getConversations: (page = 1, pageSize = 20) =>
    api.get(`/api/conversations?page=${page}&pageSize=${pageSize}`),
  getUnreadCount: () => api.get('/api/conversations/unread-count'),
  getConversation: (id) => api.get(`/api/conversations/${id}`),
  getMessages: (id, page = 1, pageSize = 50) =>
    api.get(`/api/conversations/${id}/messages?page=${page}&pageSize=${pageSize}`),
  sendMessage: (id, content) =>
    api.post(`/api/conversations/${id}/messages`, { content }),
  markRead: (id) => api.post(`/api/conversations/${id}/read`, {}),
  reportConversation: (id, reason) =>
    api.post(`/api/conversations/${id}/report`, { reason }),
};
