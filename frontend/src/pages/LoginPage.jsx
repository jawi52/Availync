import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi } from '../services/authApi.js';

export default function LoginPage() {
  const { login } = useAuth();
  const navigate = useNavigate();

  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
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
      <div className="av-card-lg p-4 p-md-5">
        <h1 className="h3 fw-bold mb-1">Welcome back</h1>
        <p className="text-muted small mb-4">Log in to manage requests, offers, and jobs on Availync.</p>

        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <div>
            <label htmlFor="login-email" className="form-label small fw-semibold">
              Email
            </label>
            <input
              id="login-email"
              type="email"
              required
              className="av-input av-input-pill"
              placeholder="you@example.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </div>

          <div>
            <label htmlFor="login-password" className="form-label small fw-semibold">
              Password
            </label>
            <input
              id="login-password"
              type="password"
              required
              className="av-input av-input-pill"
              placeholder="Enter your password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </div>

          <div className="d-flex align-items-center justify-content-between small">
            <label className="d-flex align-items-center gap-2" style={{ cursor: 'pointer' }}>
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

          <ErrorBanner error={error} />

          <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press w-100 mt-1">
            {loading ? 'Logging in...' : 'Log in'}
          </button>
        </form>

        <div className="d-flex align-items-center gap-2 my-3 text-muted small">
          <hr className="flex-grow-1 my-0" />
          <span>or</span>
          <hr className="flex-grow-1 my-0" />
        </div>

        <button
          type="button"
          onClick={() => authApi.googleSignIn()}
          className="av-btn av-btn-outline av-btn-press w-100 d-flex align-items-center justify-content-center gap-2"
        >
          <span>Continue with Google</span>
        </button>

        <div className="text-center small text-muted mt-4">
          New to Availync?{' '}
          <Link to="/register" className="fw-semibold" style={{ color: 'var(--av-coral)' }}>
            Create an account
          </Link>
        </div>
      </div>
    </div>
  );
}
