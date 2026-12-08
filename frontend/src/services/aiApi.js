import { api } from './apiClient.js';

export const aiApi = {
  nlpSearch(payload) {
    return api.post('/api/ai/search', payload, { skipCsrf: true });
  },

  sendAssistantMessage(payload) {
    return api.post('/api/ai/assistant/chat', payload, { skipCsrf: true });
  },

  getAssistantHistory(conversationId, guestSessionId) {
    const qs = guestSessionId ? `?guestSessionId=${encodeURIComponent(guestSessionId)}` : '';
    return api.get(`/api/ai/assistant/history/${encodeURIComponent(conversationId)}${qs}`);
  },

  clearAssistantConversation(conversationId, guestSessionId) {
    const qs = guestSessionId ? `?guestSessionId=${encodeURIComponent(guestSessionId)}` : '';
    return api.delete(`/api/ai/assistant/${encodeURIComponent(conversationId)}${qs}`, { skipCsrf: true });
  },

  getHealth() {
    return api.get('/api/ai/health');
  },
};
