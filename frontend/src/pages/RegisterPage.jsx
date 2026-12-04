import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi } from '../services/authApi.js';

export default function RegisterPage() {
  const { refreshUser } = useAuth();
  const navigate = useNavigate();

  const [displayName, setDisplayName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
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
    <div className="container py-5 av-page-enter" style={{ maxWidth: 480 }}>
      <div className="av-card-lg p-4 p-md-5">
        <h1 className="h3 fw-bold mb-1">Create your account</h1>
        <p className="text-muted small mb-4">Sign up to book trusted pros or offer your services on Availync.</p>

        <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
          <div>
            <label htmlFor="reg-name" className="form-label small fw-semibold">
              Full name
            </label>
            <input
              id="reg-name"
              type="text"
              required
              maxLength={100}
              className="av-input av-input-pill"
              placeholder="e.g. Ayesha Khan"
              value={displayName}
              onChange={(e) => setDisplayName(e.target.value)}
            />
          </div>

          <div>
            <label htmlFor="reg-email" className="form-label small fw-semibold">
              Email
            </label>
            <input
              id="reg-email"
              type="email"
              required
              className="av-input av-input-pill"
              placeholder="you@example.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </div>

          <div>
            <label htmlFor="reg-password" className="form-label small fw-semibold">
              Password (min 10 characters)
            </label>
            <input
              id="reg-password"
              type="password"
              required
              minLength={10}
              className="av-input av-input-pill"
              placeholder="At least 10 characters"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </div>

          <div>
            <label htmlFor="reg-confirm" className="form-label small fw-semibold">
              Confirm password
            </label>
            <input
              id="reg-confirm"
              type="password"
              required
              minLength={10}
              className="av-input av-input-pill"
              placeholder="Re-enter password"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
          </div>

          <label className="d-flex align-items-start gap-2 small text-muted" style={{ cursor: 'pointer' }}>
            <input
              type="checkbox"
              className="form-check-input mt-1 flex-shrink-0"
              checked={acceptTerms}
              onChange={(e) => setAcceptTerms(e.target.checked)}
            />
            <span>I accept Availync&apos;s Terms of Service and confirm I am at least 18 years old.</span>
          </label>

          <ErrorBanner error={error} />

          <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press w-100 mt-1">
            {loading ? 'Creating account...' : 'Sign up'}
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
          Already have an account?{' '}
          <Link to="/login" className="fw-semibold" style={{ color: 'var(--av-aubergine)' }}>
            Log in
          </Link>
        </div>
      </div>
    </div>
  );
}
