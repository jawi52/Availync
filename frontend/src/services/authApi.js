import { api, clearCsrfToken } from './apiClient.js';

const BASE_URL = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/$/, '');

export const CURRENT_TERMS_VERSION = '2026-12';

function normalizeReturnOrigin(rawOrigin) {
  const value = String(rawOrigin || window.location.origin).replace(/\/$/, '');
  if (/^https?:\/\/www\.availync\.app$/i.test(value)) {
    return 'https://availync.app';
  }
  return value;
}

export const authApi = {
  getMe: () => api.get('/api/auth/me'),
  getSession: () => api.get('/api/auth/session'),
  googleSignIn: ({ acceptTerms = false, termsVersion = CURRENT_TERMS_VERSION, returnOrigin = window.location.origin } = {}) => {
    const normalizedOrigin = normalizeReturnOrigin(returnOrigin);
    const params = new URLSearchParams({
      returnOrigin: normalizedOrigin,
      acceptTerms: acceptTerms ? 'true' : 'false',
      termsVersion,
    });
    window.location.assign(`${BASE_URL}/api/auth/google/start?${params.toString()}`);
  },
  login: async (payload) => {
    const res = await api.post('/api/auth/login', payload);
    clearCsrfToken();
    return res;
  },
  register: async (payload) => {
    const res = await api.post('/api/auth/register', { termsVersion: CURRENT_TERMS_VERSION, ...payload });
    if (!res?.verificationRequired) clearCsrfToken();
    return res;
  },
  verifyEmailOtp: async (payload) => {
    const res = await api.post('/api/auth/otp/verify-email', payload);
    clearCsrfToken();
    return res;
  },
  resendVerificationOtp: (email) => api.post('/api/auth/otp/resend-verification', { email }),
  requestLoginOtp: (email) => api.post('/api/auth/otp/login/request', { email }),
  verifyLoginOtp: async (payload) => {
    const res = await api.post('/api/auth/otp/login/verify', payload);
    clearCsrfToken();
    return res;
  },
  setPassword: (payload) => api.post('/api/auth/set-password', payload),
  acceptTerms: (acceptTerms = true, termsVersion = CURRENT_TERMS_VERSION) =>
    api.post('/api/auth/accept-terms', { acceptTerms, termsVersion }),
  logout: async () => {
    const res = await api.post('/api/auth/logout', {});
    clearCsrfToken();
    return res;
  },
  confirmEmail: (userId, token) => api.post('/api/auth/confirm-email', { userId, token }),
  resendConfirmation: (email) => api.post('/api/auth/otp/resend-verification', { email }),
  forgotPassword: (email) => api.post('/api/auth/forgot-password', { email }),
  resetPassword: (payload) => api.post('/api/auth/reset-password', payload),
  resetPasswordWithOtp: (payload) => api.post('/api/auth/password-reset/otp', payload),
  requestEmailChangeReauth: () => api.post('/api/auth/email/change-reauth', {}),
  requestEmailChange: (payload) => api.post('/api/auth/email/change-request', payload),
  confirmEmailChange: async (payload) => {
    const res = await api.post('/api/auth/email/change-confirm', payload);
    clearCsrfToken();
    return res;
  },
  adminLogin: async (payload) => {
    const res = await api.post('/api/admin/auth/login', payload);
    clearCsrfToken();
    return res;
  },
  adminMfaSetupStatus: () => api.get('/api/admin/auth/mfa/setup-status'),
  adminMfaSetup: (setupToken) => api.post('/api/admin/auth/mfa/setup', setupToken ? { setupToken } : {}),
  adminMfaConfirm: async (payload) => {
    const res = await api.post('/api/admin/auth/mfa/confirm', payload);
    clearCsrfToken();
    return res;
  },
  adminMfaVerify: async (payload) => {
    const res = await api.post('/api/admin/auth/mfa/verify', payload);
    clearCsrfToken();
    return res;
  },
  adminRegenerateRecoveryCodes: (code) => api.post('/api/admin/auth/mfa/recovery-codes/regenerate', { code }),
  adminStartMfaReenroll: (password) => api.post('/api/admin/auth/mfa/reenroll/start', { password }),
};

// Wraps session probing, OAuth sign-in, OTP auth, email-change re-authentication, and admin MFA endpoints.
