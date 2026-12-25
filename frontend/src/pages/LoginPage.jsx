import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi } from '../services/authApi.js';

function GoogleIcon() {
  return (
    <svg width="17" height="17" viewBox="0 0 24 24" aria-hidden="true">
      <path fill="#4285F4" d="M23.52 12.27c0-.85-.08-1.68-.22-2.48H12v4.69h6.46a5.52 5.52 0 0 1-2.4 3.62v3.01h3.88c2.27-2.09 3.58-5.17 3.58-8.84z" />
      <path fill="#34A853" d="M12 24c3.24 0 5.96-1.07 7.94-2.9l-3.88-3.01c-1.07.72-2.45 1.15-4.06 1.15-3.12 0-5.77-2.11-6.72-4.95H1.27v3.11A12 12 0 0 0 12 24z" />
      <path fill="#FBBC05" d="M5.28 14.29A7.2 7.2 0 0 1 4.9 12c0-.79.14-1.56.38-2.29V6.6H1.27A12 12 0 0 0 0 12c0 1.94.46 3.77 1.27 5.4l4.01-3.11z" />
      <path fill="#EA4335" d="M12 4.75c1.76 0 3.34.61 4.58 1.8l3.44-3.44C17.95 1.19 15.24 0 12 0A12 12 0 0 0 1.27 6.6l4.01 3.11c.95-2.84 3.6-4.96 6.72-4.96z" />
    </svg>
  );
}

const OAUTH_STATUS_MESSAGES = {
  terms_required: 'Please register and accept the Terms of Service before signing up with Google.',
  account_exists_link_required: 'An account with this email already exists. Please log in with your password.',
  admin_portal_required: 'Administrators must sign in through the dedicated Admin Portal with MFA.',
  account_locked: 'This account is temporarily locked. Please try again later.',
  google_email_not_verified: 'Your Google account email is not verified.',
  account_unavailable: 'This account is inactive or unavailable.',
  google_auth_failed: 'Google sign-in could not be completed. Please try again.',
};

export default function LoginPage() {
  const { login, refreshUser, setActiveMode } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const oauthStatus = searchParams.get('status');

  const [authMode, setAuthMode] = useState('password'); // 'password' | 'otp' | 'verify-email'
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [otpCode, setOtpCode] = useState('');
  const [otpSent, setOtpSent] = useState(false);
  const [infoMessage, setInfoMessage] = useState(null);
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(() => (oauthStatus ? OAUTH_STATUS_MESSAGES[oauthStatus] || null : null));

  const redirectAfterSignIn = (me) => {
    const roles = me?.roles || [];
    if (roles.some((r) => r.toLowerCase() === 'admin')) {
      navigate('/admin');
    } else if (me?.hasProviderProfile) {
      setActiveMode('provider');
      navigate('/provider/dashboard');
    } else {
      setActiveMode('customer');
      navigate('/customer/dashboard');
    }
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setInfoMessage(null);
    setLoading(true);
    try {
      const me = await login({ email: email.trim(), password, rememberMe });
      redirectAfterSignIn(me);
    } catch (err) {
      if (err?.data?.error === 'email_verification_required') {
        setAuthMode('verify-email');
      }
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleRequestLoginOtp = async (e) => {
    e.preventDefault();
    setError(null);
    setInfoMessage(null);
    setLoading(true);
    try {
      const res = await authApi.requestLoginOtp(email.trim());
      setOtpSent(true);
      setOtpCode('');
      setInfoMessage(res?.message || 'If an eligible account exists, a one-time code has been sent.');
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleVerifyLoginOtp = async (e) => {
    e.preventDefault();
    setError(null);
    setInfoMessage(null);
    setLoading(true);
    try {
      await authApi.verifyLoginOtp({ email: email.trim(), code: otpCode.trim(), rememberMe });
      const me = await refreshUser();
      redirectAfterSignIn(me);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleVerifyPendingEmail = async (e) => {
    e.preventDefault();
    setError(null);
    setInfoMessage(null);
    setLoading(true);
    try {
      await authApi.verifyEmailOtp({ email: email.trim(), code: otpCode.trim() });
      const me = await refreshUser();
      redirectAfterSignIn(me);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleResendEmailVerification = async () => {
    setError(null);
    setInfoMessage(null);
    setLoading(true);
    try {
      const res = await authApi.resendVerificationOtp(email.trim());
      setInfoMessage(res?.message || 'Verification code sent.');
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 460 }}>
      <div
        className="bg-white p-4 p-md-5"
        style={{
          border: '1px solid var(--av-border)',
          borderRadius: '12px',
          boxShadow: '0 18px 46px rgba(19, 46, 38, 0.14), 0 4px 14px rgba(19, 46, 38, 0.06)',
        }}
      >
        <div className="text-center mb-3">
          <h1 className="h3 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
            Log in
          </h1>
          <p className="small mb-0" style={{ color: 'var(--av-muted)' }}>
            Log in to continue
          </p>
        </div>

        <div className="d-flex gap-2 mb-4 p-1 rounded-3" style={{ backgroundColor: 'var(--av-bg)' }} role="tablist">
          <button
            type="button"
            role="tab"
            aria-selected={authMode === 'password'}
            onClick={() => {
              setAuthMode('password');
              setError(null);
              setInfoMessage(null);
            }}
            className={`btn btn-sm flex-grow-1 fw-semibold ${authMode === 'password' ? 'bg-white shadow-sm' : 'text-muted'}`}
            style={{ borderRadius: '8px', color: authMode === 'password' ? 'var(--av-aubergine)' : undefined }}
          >
            Password
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={authMode === 'otp'}
            onClick={() => {
              setAuthMode('otp');
              setOtpSent(false);
              setOtpCode('');
              setError(null);
              setInfoMessage(null);
            }}
            className={`btn btn-sm flex-grow-1 fw-semibold ${authMode === 'otp' ? 'bg-white shadow-sm' : 'text-muted'}`}
            style={{ borderRadius: '8px', color: authMode === 'otp' ? 'var(--av-aubergine)' : undefined }}
          >
            Email OTP
          </button>
        </div>

        {infoMessage && (
          <div className="alert alert-success py-2 small mb-3" role="status">
            {infoMessage}
          </div>
        )}

        {authMode === 'verify-email' ? (
          <form onSubmit={handleVerifyPendingEmail} className="d-flex flex-column gap-3">
            <input
              type="email"
              required
              className="av-input-underline"
              placeholder="Email"
              aria-label="Email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            <input
              type="text"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              required
              className="av-input av-input-pill text-center fw-bold"
              style={{ letterSpacing: '0.3em' }}
              placeholder="6-digit verification code"
              aria-label="Email verification code"
              value={otpCode}
              onChange={(e) => setOtpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
            />
            <ErrorBanner error={error} />
            <button
              type="submit"
              disabled={loading || otpCode.length !== 6}
              className="av-btn av-btn-aubergine av-btn-press w-100"
              style={{ borderRadius: '8px', padding: '0.72rem 1.25rem' }}
            >
              {loading ? 'Verifying...' : 'Verify email & log in'}
            </button>
            <button
              type="button"
              onClick={handleResendEmailVerification}
              disabled={loading}
              className="btn btn-link btn-sm text-decoration-underline fw-semibold"
              style={{ color: 'var(--av-aubergine)' }}
            >
              Resend verification code
            </button>
          </form>
        ) : authMode === 'otp' ? (
          <form onSubmit={otpSent ? handleVerifyLoginOtp : handleRequestLoginOtp} className="d-flex flex-column gap-3">
            <input
              id="otp-login-email"
              type="email"
              required
              disabled={otpSent}
              className="av-input-underline"
              placeholder="Email"
              aria-label="Email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            {otpSent && (
              <>
                <input
                  id="otp-login-code"
                  type="text"
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  maxLength={6}
                  required
                  className="av-input av-input-pill text-center fw-bold fs-5"
                  style={{ letterSpacing: '0.35em' }}
                  placeholder="000000"
                  aria-label="One-time sign-in code"
                  value={otpCode}
                  onChange={(e) => setOtpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
                />
                <label className="d-flex align-items-center gap-2 small text-muted" style={{ cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    className="form-check-input mt-0"
                    checked={rememberMe}
                    onChange={(e) => setRememberMe(e.target.checked)}
                  />
                  <span>Remember me</span>
                </label>
              </>
            )}
            <ErrorBanner error={error} />
            <button
              type="submit"
              disabled={loading || (otpSent && otpCode.length !== 6)}
              className="av-btn av-btn-aubergine av-btn-press w-100 mt-1"
              style={{ borderRadius: '8px', padding: '0.72rem 1.25rem' }}
            >
              {loading ? 'Processing...' : otpSent ? 'Verify code & log in' : 'Send one-time code'}
            </button>
            {otpSent && (
              <div className="d-flex justify-content-between small">
                <button
                  type="button"
                  onClick={handleRequestLoginOtp}
                  disabled={loading}
                  className="btn btn-link btn-sm px-0 text-decoration-underline fw-semibold"
                  style={{ color: 'var(--av-aubergine)' }}
                >
                  Resend code
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setOtpSent(false);
                    setOtpCode('');
                    setError(null);
                    setInfoMessage(null);
                  }}
                  className="btn btn-link btn-sm px-0 text-muted"
                >
                  Change email
                </button>
              </div>
            )}
          </form>
        ) : (
        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <div>
            <input
              id="login-email"
              type="email"
              required
              className="av-input-underline"
              placeholder="Email"
              aria-label="Email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </div>

          <div className="position-relative">
            <input
              id="login-password"
              type={showPassword ? 'text' : 'password'}
              required
              className="av-input-underline pe-5"
              placeholder="Password"
              aria-label="Password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
            <button
              type="button"
              onClick={() => setShowPassword((v) => !v)}
              className="btn btn-link btn-sm position-absolute top-50 end-0 translate-middle-y text-decoration-none fw-semibold px-0"
              style={{ color: 'var(--av-muted)', fontSize: '0.75rem' }}
              aria-label={showPassword ? 'Hide password' : 'Show password'}
            >
              {showPassword ? 'Hide' : 'Show'}
            </button>
          </div>

          <ErrorBanner error={error} />

          <button
            type="submit"
            disabled={loading}
            className="av-btn av-btn-aubergine av-btn-press w-100 mt-2"
            style={{ borderRadius: '8px', padding: '0.72rem 1.25rem' }}
          >
            {loading ? 'Logging in...' : 'Log in'}
          </button>

          <div className="d-flex align-items-center justify-content-between small mt-1">
            <label className="d-flex align-items-center gap-2 text-muted" style={{ cursor: 'pointer' }}>
              <input
                type="checkbox"
                className="form-check-input mt-0"
                checked={rememberMe}
                onChange={(e) => setRememberMe(e.target.checked)}
              />
              <span>Remember me</span>
            </label>
            <Link to="/forgot-password" className="fw-semibold" style={{ color: 'var(--av-aubergine)' }}>
              Forgot password?
            </Link>
          </div>
        </form>
        )}

        <div className="d-flex align-items-center gap-3 my-4">
          <hr className="flex-grow-1 my-0" style={{ borderColor: 'var(--av-border)' }} />
          <span
            className="text-uppercase fw-semibold"
            style={{ fontSize: '0.68rem', letterSpacing: '0.08em', color: 'var(--av-muted)' }}
          >
            Access quickly
          </span>
          <hr className="flex-grow-1 my-0" style={{ borderColor: 'var(--av-border)' }} />
        </div>

        <button
          type="button"
          onClick={() => authApi.googleSignIn({ acceptTerms: false })}
          className="av-btn av-btn-outline av-btn-press w-100 d-flex align-items-center justify-content-center gap-2"
          style={{ borderRadius: '8px', borderColor: 'var(--av-border-strong)', color: 'var(--av-aubergine)' }}
        >
          <GoogleIcon />
          <span>Sign in with Google</span>
        </button>
      </div>

      <div className="text-center small text-muted mt-3">
        New to Availync?{' '}
        <Link to="/register" className="fw-semibold text-decoration-underline" style={{ color: 'var(--av-aubergine)' }}>
          Sign up
        </Link>
      </div>
    </div>
  );
}
