import { api } from './apiClient.js';

export const aiApi = {
  nlpSearch(payload) {
    return api.post('/api/ai/search', payload);
  },

  sendAssistantMessage(payload) {
    return api.post('/api/ai/assistant/chat', payload);
  },

  getAssistantHistory(conversationId, guestSessionId) {
    const qs = guestSessionId ? `?guestSessionId=${encodeURIComponent(guestSessionId)}` : '';
    return api.get(`/api/ai/assistant/history/${encodeURIComponent(conversationId)}${qs}`);
  },

  clearAssistantConversation(conversationId, guestSessionId) {
    const qs = guestSessionId ? `?guestSessionId=${encodeURIComponent(guestSessionId)}` : '';
    return api.delete(`/api/ai/assistant/${encodeURIComponent(conversationId)}${qs}`);
  },

  getHealth() {
    return api.get('/api/ai/health');
  },
};

// Wraps CSRF-protected NLP search, assistant chat, history, clearing, and health API calls.
