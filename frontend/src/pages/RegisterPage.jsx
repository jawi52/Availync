import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { authApi } from '../services/authApi.js';

export default function RegisterPage() {
  const [displayName, setDisplayName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [acceptTerms, setAcceptTerms] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [successMsg, setSuccessMsg] = useState(null);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setSuccessMsg(null);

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
      const res = await authApi.register({
        displayName: displayName.trim(),
        email: email.trim(),
        password,
        confirmPassword,
        acceptTerms,
      });
      setSuccessMsg(
        res?.message ||
          'If registration can be completed, confirmation instructions have been sent to your email.'
      );
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 480 }}>
      <div className="av-card-lg p-4 p-md-5">
        <h1 className="h3 fw-bold mb-1">Create your Availync account</h1>
        <p className="text-muted small mb-4">Hire local pros or offer your services across Pakistan.</p>

        {successMsg ? (
          <div className="p-4 rounded-3" style={{ backgroundColor: 'var(--av-success-soft)', color: 'var(--av-success)' }}>
            <div className="fw-bold mb-1">Check your email</div>
            <p className="small mb-3">{successMsg}</p>
            <Link to="/login" className="av-btn av-btn-aubergine av-btn-press btn-sm">
              Go to Log in
            </Link>
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
            <div>
              <label htmlFor="reg-name" className="form-label small fw-semibold">
                Full name
              </label>
              <input
                id="reg-name"
                type="text"
                required
                className="av-input av-input-pill"
                placeholder="e.g. Sara Ahmed"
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
              <label htmlFor="reg-pass" className="form-label small fw-semibold">
                Password (min 10 characters)
              </label>
              <input
                id="reg-pass"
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
                className="av-input av-input-pill"
                placeholder="Repeat password"
                value={confirmPassword}
                onChange={(e) => setConfirmPassword(e.target.value)}
              />
            </div>

            <label className="d-flex align-items-center gap-2 small" style={{ cursor: 'pointer' }}>
              <input
                type="checkbox"
                className="form-check-input mt-0"
                checked={acceptTerms}
                onChange={(e) => setAcceptTerms(e.target.checked)}
              />
              <span>I accept the Availync terms of service.</span>
            </label>

            <ErrorBanner error={error} />

            <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press w-100 mt-1">
              {loading ? 'Creating account...' : 'Sign up'}
            </button>
          </form>
        )}

        <div className="text-center small text-muted mt-4">
          Already have an account?{' '}
          <Link to="/login" className="fw-semibold" style={{ color: 'var(--av-coral)' }}>
            Log in
          </Link>
        </div>
      </div>
    </div>
  );
}
