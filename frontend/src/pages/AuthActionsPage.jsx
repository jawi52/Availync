import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { authApi } from '../services/authApi.js';

export function ForgotPasswordPage() {
  const [email, setEmail] = useState('');
  const [otpCode, setOtpCode] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [message, setMessage] = useState(null);
  const [resetDone, setResetDone] = useState(false);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      const res = await authApi.forgotPassword(email.trim());
      setMessage(res?.message || 'If an eligible account exists, password-reset instructions have been sent.');
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleResetWithOtp = async (e) => {
    e.preventDefault();
    setError(null);
    if (newPassword.length < 10) {
      setError('New password must be at least 10 characters long.');
      return;
    }
    if (newPassword !== confirmPassword) {
      setError('Passwords do not match.');
      return;
    }
    setLoading(true);
    try {
      await authApi.resetPasswordWithOtp({
        email: email.trim(),
        code: otpCode.trim(),
        newPassword,
        confirmPassword,
      });
      setResetDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 460 }}>
      <div className="av-card-lg p-4 p-md-5 av-page-enter">
        <h1 className="av-serif-heading h2 mb-2" style={{ color: 'var(--av-dark)' }}>Reset your password</h1>
        <p className="text-muted small mb-4">Enter your email address and we will send both a 6-digit reset code and a reset link.</p>

        {resetDone ? (
          <div>
            <div className="p-3 rounded-3 small mb-3" style={{ backgroundColor: 'var(--av-success-soft)', color: 'var(--av-success)' }}>
              Password has been reset successfully. A confirmation email has been sent to your address.
            </div>
            <Link to="/login" className="av-btn av-btn-aubergine av-btn-press">
              Continue to Log in
            </Link>
          </div>
        ) : message ? (
          <form onSubmit={handleResetWithOtp} className="d-flex flex-column gap-3">
            <div className="p-3 rounded-3 small" style={{ backgroundColor: 'var(--av-success-soft)', color: 'var(--av-success)' }}>
              {message}
            </div>
            <input
              type="text"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              required
              className="av-input av-input-pill text-center fw-bold"
              style={{ letterSpacing: '0.3em' }}
              placeholder="6-digit reset code"
              aria-label="Password reset code"
              value={otpCode}
              onChange={(e) => setOtpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
            />
            <input
              type="password"
              required
              minLength={10}
              className="av-input av-input-pill"
              placeholder="New password (min 10 chars)"
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
            />
            <input
              type="password"
              required
              className="av-input av-input-pill"
              placeholder="Confirm new password"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
            <ErrorBanner error={error} />
            <button type="submit" disabled={loading || otpCode.length !== 6} className="av-btn av-btn-aubergine av-btn-press">
              {loading ? 'Resetting...' : 'Reset password with code'}
            </button>
            <button
              type="button"
              onClick={() => {
                setMessage(null);
                setOtpCode('');
                setError(null);
              }}
              className="btn btn-link btn-sm px-0 text-muted text-start"
            >
              Send to a different email
            </button>
          </form>
        ) : (
          <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
            <input
              type="email"
              required
              className="av-input av-input-pill"
              placeholder="you@example.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            <ErrorBanner error={error} />
            <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press">
              {loading ? 'Sending...' : 'Send reset code & link'}
            </button>
          </form>
        )}

        <div className="mt-3 small">
          <Link to="/login" className="fw-semibold" style={{ color: 'var(--av-aubergine)' }}>
            &larr; Back to Log in
          </Link>
        </div>
      </div>
    </div>
  );
}

export function ResetPasswordPage() {
  const [searchParams] = useSearchParams();
  const userId = searchParams.get('userId');
  const token = searchParams.get('token');

  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [done, setDone] = useState(false);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    if (newPassword !== confirmPassword) {
      setError('Passwords do not match.');
      return;
    }
    setLoading(true);
    try {
      await authApi.resetPassword({
        userId: Number(userId),
        token,
        newPassword,
        confirmPassword,
      });
      setDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 460 }}>
      <div className="av-card-lg p-4 p-md-5 av-page-enter">
        <h1 className="av-serif-heading h2 mb-3" style={{ color: 'var(--av-dark)' }}>Choose a new password</h1>
        {done ? (
          <div>
            <p className="small text-success fw-semibold">Password reset successfully.</p>
            <Link to="/login" className="av-btn av-btn-aubergine av-btn-press">
              Log in
            </Link>
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="d-flex flex-column gap-3">
            <input
              type="password"
              required
              minLength={10}
              className="av-input av-input-pill"
              placeholder="New password (min 10 chars)"
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
            />
            <input
              type="password"
              required
              className="av-input av-input-pill"
              placeholder="Confirm new password"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
            <ErrorBanner error={error} />
            <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press">
              {loading ? 'Resetting...' : 'Reset password'}
            </button>
          </form>
        )}
      </div>
    </div>
  );
}

export function VerifyEmailPage() {
  const [searchParams] = useSearchParams();
  const userId = searchParams.get('userId');
  const token = searchParams.get('token');
  const [status, setStatus] = useState(() => (!userId || !token ? 'error' : 'verifying'));
  const [message, setMessage] = useState(() =>
    !userId || !token ? 'Invalid email confirmation link.' : 'Verifying your email address...'
  );

  useEffect(() => {
    if (!userId || !token) return;
    authApi
      .confirmEmail(userId, token)
      .then((res) => {
        setStatus('success');
        setMessage(res?.message || 'Email confirmed successfully.');
      })
      .catch((err) => {
        setStatus('error');
        setMessage(err?.message || 'Confirmation link is invalid or expired.');
      });
  }, [userId, token]);

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 460 }}>
      <div className="av-card-lg p-4 p-md-5 text-center av-page-enter">
        <h1 className="av-serif-heading h3 mb-2" style={{ color: 'var(--av-dark)' }}>Email Verification</h1>
        <p className={`small mb-4 ${status === 'error' ? 'text-danger' : 'text-muted'}`}>{message}</p>
        <Link to="/login" className="av-btn av-btn-aubergine av-btn-press">
          Continue to Log in
        </Link>
      </div>
    </div>
  );
}
