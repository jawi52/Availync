import { api, clearCsrfToken } from './apiClient.js';

const BASE_URL = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/$/, '');

export const authApi = {
  getMe: () => api.get('/api/auth/me'),
  googleSignIn: (returnOrigin = window.location.origin) => {
    window.location.assign(
      `${BASE_URL}/api/auth/google/start?returnOrigin=${encodeURIComponent(returnOrigin)}`
    );
  },
  login: async (payload) => {
    const res = await api.post('/api/auth/login', payload);
    clearCsrfToken();
    return res;
  },
  register: (payload) => api.post('/api/auth/register', payload),
  logout: async () => {
    const res = await api.post('/api/auth/logout', {});
    clearCsrfToken();
    return res;
  },
  confirmEmail: (userId, token) => api.post('/api/auth/confirm-email', { userId, token }),
  resendConfirmation: (email) => api.post('/api/auth/resend-confirmation', { email }),
  forgotPassword: (email) => api.post('/api/auth/forgot-password', { email }),
  resetPassword: (payload) => api.post('/api/auth/reset-password', payload),
};
