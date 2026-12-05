import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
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

export default function RegisterPage() {
  const { refreshUser } = useAuth();
  const navigate = useNavigate();

  const [displayName, setDisplayName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [acceptTerms, setAcceptTerms] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);

    if (!displayName.trim()) {
      setError('Full name is required.');
      return;
    }
    if (password.length < 10) {
      setError('Password must be at least 10 characters long.');
      return;
    }
    if (password !== confirmPassword) {
      setError('Passwords do not match.');
      return;
    }
    if (!acceptTerms) {
      setError('Please accept the terms before registering.');
      return;
    }

    setLoading(true);
    try {
      await authApi.register({
        displayName: displayName.trim(),
        email: email.trim(),
        password,
        confirmPassword,
        acceptTerms,
      });
      await refreshUser();
      navigate('/customer/dashboard');
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-4 av-page-enter" style={{ maxWidth: 460 }}>
      <div
        className="bg-white p-4 p-md-5"
        style={{
          border: '1px solid var(--av-border)',
          borderRadius: '12px',
          boxShadow: '0 18px 46px rgba(19, 46, 38, 0.14), 0 4px 14px rgba(19, 46, 38, 0.06)',
        }}
      >
        <div className="text-center mb-4">
          <h1 className="h3 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
            Sign up
          </h1>
          <p className="small mb-0" style={{ color: 'var(--av-muted)' }}>
            Sign up to continue
          </p>
        </div>

        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <div>
            <input
              id="reg-name"
              type="text"
              required
              maxLength={100}
              className="av-input-underline"
              placeholder="Name"
              aria-label="Full name"
              value={displayName}
              onChange={(e) => setDisplayName(e.target.value)}
            />
          </div>

          <div>
            <input
              id="reg-email"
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
              id="reg-password"
              type={showPassword ? 'text' : 'password'}
              required
              minLength={10}
              className="av-input-underline pe-5"
              placeholder="Password (min 10 characters)"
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

          <div>
            <input
              id="reg-confirm"
              type={showPassword ? 'text' : 'password'}
              required
              minLength={10}
              className="av-input-underline"
              placeholder="Confirm password"
              aria-label="Confirm password"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
          </div>

          <ErrorBanner error={error} />

          <button
            type="submit"
            disabled={loading}
            className="av-btn av-btn-aubergine av-btn-press w-100 mt-2"
            style={{ borderRadius: '8px', padding: '0.72rem 1.25rem' }}
          >
            {loading ? 'Creating account...' : 'Sign up'}
          </button>

          <label className="d-flex align-items-start gap-2 small text-muted mt-1" style={{ cursor: 'pointer' }}>
            <input
              type="checkbox"
              className="form-check-input mt-1 flex-shrink-0"
              style={{ accentColor: 'var(--av-aubergine)' }}
              checked={acceptTerms}
              onChange={(e) => setAcceptTerms(e.target.checked)}
            />
            <span>
              I accept Availync&apos;s{' '}
              <Link to="/legal/terms" className="fw-semibold text-decoration-underline" style={{ color: 'var(--av-aubergine)' }}>
                Terms of Service
              </Link>{' '}
              and confirm I am 18+.
            </span>
          </label>
        </form>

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
          onClick={() => authApi.googleSignIn()}
          className="av-btn av-btn-outline av-btn-press w-100 d-flex align-items-center justify-content-center gap-2"
          style={{ borderRadius: '8px', borderColor: 'var(--av-border-strong)', color: 'var(--av-aubergine)' }}
        >
          <GoogleIcon />
          <span>Google</span>
        </button>
      </div>

      <div className="text-center small text-muted mt-3">
        Already have an account?{' '}
        <Link to="/login" className="fw-semibold text-decoration-underline" style={{ color: 'var(--av-aubergine)' }}>
          Log in
        </Link>
      </div>
    </div>
  );
}
