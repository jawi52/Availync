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

export default function LoginPage() {
  const { login } = useAuth();
  const navigate = useNavigate();

  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      const me = await login({ email: email.trim(), password, rememberMe });
      const roles = me?.roles || [];
      if (roles.some((r) => r.toLowerCase() === 'admin')) {
        navigate('/admin');
      } else if (me?.hasProviderProfile) {
        navigate('/provider/dashboard');
      } else {
        navigate('/customer/dashboard');
      }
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
        <div className="text-center mb-4">
          <h1 className="h3 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
            Log in
          </h1>
          <p className="small mb-0" style={{ color: 'var(--av-muted)' }}>
            Log in to continue
          </p>
        </div>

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
        New to Availync?{' '}
        <Link to="/register" className="fw-semibold text-decoration-underline" style={{ color: 'var(--av-aubergine)' }}>
          Sign up
        </Link>
      </div>
    </div>
  );
}
