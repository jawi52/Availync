import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi, CURRENT_TERMS_VERSION } from '../services/authApi.js';

export default function AccountSecurityPage() {
  const { user, refreshUser } = useAuth();
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [savingPassword, setSavingPassword] = useState(false);
  const [passwordError, setPasswordError] = useState(null);
  const [passwordSuccess, setPasswordSuccess] = useState('');

  const [acceptUpdatedTerms, setAcceptUpdatedTerms] = useState(false);
  const [savingTerms, setSavingTerms] = useState(false);
  const [termsError, setTermsError] = useState(null);
  const [termsSuccess, setTermsSuccess] = useState('');

  const [newEmail, setNewEmail] = useState('');
  const [currentPasswordForEmail, setCurrentPasswordForEmail] = useState('');
  const [emailOtpCode, setEmailOtpCode] = useState('');
  const [emailOtpSent, setEmailOtpSent] = useState(false);
  const [savingEmail, setSavingEmail] = useState(false);
  const [emailError, setEmailError] = useState(null);
  const [emailSuccess, setEmailSuccess] = useState('');

  const handleSetPassword = async (e) => {
    e.preventDefault();
    setPasswordError(null);
    setPasswordSuccess('');
    if (newPassword.length < 10) {
      setPasswordError('Password must be at least 10 characters long.');
      return;
    }
    if (newPassword !== confirmPassword) {
      setPasswordError('Passwords do not match.');
      return;
    }
    setSavingPassword(true);
    try {
      const res = await authApi.setPassword({ newPassword, confirmPassword });
      setPasswordSuccess(res?.message || 'Password set successfully.');
      setNewPassword('');
      setConfirmPassword('');
      await refreshUser();
    } catch (err) {
      setPasswordError(err);
    } finally {
      setSavingPassword(false);
    }
  };

  const handleAcceptTerms = async (e) => {
    e.preventDefault();
    setTermsError(null);
    setTermsSuccess('');
    if (!acceptUpdatedTerms) {
      setTermsError('Please confirm that you accept the Terms of Service.');
      return;
    }
    setSavingTerms(true);
    try {
      await authApi.acceptTerms(true, CURRENT_TERMS_VERSION);
      setTermsSuccess(`Recorded acceptance of Terms version ${CURRENT_TERMS_VERSION}.`);
      setAcceptUpdatedTerms(false);
      await refreshUser();
    } catch (err) {
      setTermsError(err);
    } finally {
      setSavingTerms(false);
    }
  };

  const handleRequestEmailChange = async (e) => {
    e.preventDefault();
    setEmailError(null);
    setEmailSuccess('');
    setSavingEmail(true);
    try {
      const res = await authApi.requestEmailChange({
        newEmail: newEmail.trim(),
        currentPassword: currentPasswordForEmail || undefined,
      });
      setEmailOtpSent(true);
      setEmailOtpCode('');
      setEmailSuccess(res?.message || 'Verification code sent to your new email address.');
    } catch (err) {
      setEmailError(err);
    } finally {
      setSavingEmail(false);
    }
  };

  const handleConfirmEmailChange = async (e) => {
    e.preventDefault();
    setEmailError(null);
    setEmailSuccess('');
    setSavingEmail(true);
    try {
      const res = await authApi.confirmEmailChange({
        newEmail: newEmail.trim(),
        code: emailOtpCode.trim(),
      });
      setEmailOtpSent(false);
      setEmailOtpCode('');
      setCurrentPasswordForEmail('');
      setNewEmail('');
      setEmailSuccess(
        res?.message || 'Email address updated. A security notification was sent to your previous address.'
      );
      await refreshUser();
    } catch (err) {
      setEmailError(err);
    } finally {
      setSavingEmail(false);
    }
  };

  return (
    <div className="av-page-enter">
      <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
        Account &amp; Security
      </h1>
      <p className="text-muted small mb-4">
        Manage sign-in methods, password access, and Terms acceptance for {user?.email}.
      </p>

      <div className="row g-4">
        <div className="col-lg-6">
          <div className="av-card p-4 h-100">
            <h2 className="h6 fw-bold mb-2">Availync Password</h2>
            {user?.hasPassword ? (
              <div>
                <p className="small text-muted mb-3">
                  Your account has an Availync password configured. You can reset it anytime if needed.
                </p>
                <Link to="/forgot-password" className="av-btn av-btn-outline btn-sm">
                  Reset password
                </Link>
              </div>
            ) : (
              <form onSubmit={handleSetPassword} className="d-flex flex-column gap-3">
                <p className="small text-muted mb-0">
                  You signed in with Google. Set an Availync password if you also want to sign in with your email and password.
                </p>
                <input
                  type="password"
                  required
                  minLength={10}
                  className="av-input av-input-pill"
                  placeholder="New password (min 10 characters)"
                  aria-label="New password"
                  value={newPassword}
                  onChange={(e) => setNewPassword(e.target.value)}
                />
                <input
                  type="password"
                  required
                  minLength={10}
                  className="av-input av-input-pill"
                  placeholder="Confirm new password"
                  aria-label="Confirm new password"
                  value={confirmPassword}
                  onChange={(e) => setConfirmPassword(e.target.value)}
                />
                <ErrorBanner error={passwordError} />
                {passwordSuccess && (
                  <div className="alert alert-success py-2 small mb-0" role="status">
                    {passwordSuccess}
                  </div>
                )}
                <button type="submit" disabled={savingPassword} className="av-btn av-btn-aubergine btn-sm align-self-start">
                  {savingPassword ? 'Saving...' : 'Set Availync password'}
                </button>
              </form>
            )}
          </div>
        </div>

        <div className="col-lg-6">
          <div className="av-card p-4 h-100">
            <h2 className="h6 fw-bold mb-2">Terms &amp; Legal Consent</h2>
            <p className="small text-muted mb-2">
              Current Terms version: <strong>{user?.currentTermsVersion || CURRENT_TERMS_VERSION}</strong>
              <br />
              Your recorded acceptance:{' '}
              <strong>{user?.acceptedTermsVersion || (user?.termsAcceptedAtUtc ? 'Legacy version' : 'Not recorded')}</strong>
            </p>
            {user?.requiresTermsAcceptance ? (
              <form onSubmit={handleAcceptTerms} className="d-flex flex-column gap-3 mt-3">
                <label className="d-flex align-items-start gap-2 small">
                  <input
                    type="checkbox"
                    className="form-check-input mt-1"
                    checked={acceptUpdatedTerms}
                    onChange={(e) => setAcceptUpdatedTerms(e.target.checked)}
                  />
                  <span>
                    I have read and accept the{' '}
                    <Link to="/legal/terms" className="fw-semibold text-decoration-underline">
                      Terms and Conditions ({CURRENT_TERMS_VERSION})
                    </Link>
                    .
                  </span>
                </label>
                <ErrorBanner error={termsError} />
                {termsSuccess && (
                  <div className="alert alert-success py-2 small mb-0" role="status">
                    {termsSuccess}
                  </div>
                )}
                <button type="submit" disabled={savingTerms} className="av-btn av-btn-aubergine btn-sm align-self-start">
                  {savingTerms ? 'Recording...' : 'Accept updated terms'}
                </button>
              </form>
            ) : (
              <div className="d-flex flex-wrap gap-2 mt-3">
                <span className="av-tag av-tag-success">Up to date</span>
                <Link to="/legal/terms" className="av-btn av-btn-outline btn-sm">
                  View Terms
                </Link>
                <Link to="/legal/privacy" className="av-btn av-btn-outline btn-sm">
                  View Privacy Policy
                </Link>
              </div>
            )}
          </div>
        </div>

        <div className="col-12">
          <div className="av-card p-4">
            <h2 className="h6 fw-bold mb-1">Email Address &amp; Security Notifications</h2>
            <p className="small text-muted mb-3">
              Current account email: <strong>{user?.email}</strong>. Changing your email requires OTP verification at the new address and alerts your previous email automatically.
            </p>
            <form
              onSubmit={emailOtpSent ? handleConfirmEmailChange : handleRequestEmailChange}
              className="row g-3 align-items-end"
            >
              <div className="col-md-5">
                <label className="form-label small fw-semibold" htmlFor="sec-new-email">
                  New email address
                </label>
                <input
                  id="sec-new-email"
                  type="email"
                  required
                  disabled={emailOtpSent}
                  className="av-input av-input-pill"
                  placeholder="new.email@example.com"
                  value={newEmail}
                  onChange={(e) => setNewEmail(e.target.value)}
                />
              </div>

              {!emailOtpSent && user?.hasPassword && (
                <div className="col-md-4">
                  <label className="form-label small fw-semibold" htmlFor="sec-cur-pass">
                    Current password
                  </label>
                  <input
                    id="sec-cur-pass"
                    type="password"
                    required
                    className="av-input av-input-pill"
                    placeholder="Confirm current password"
                    value={currentPasswordForEmail}
                    onChange={(e) => setCurrentPasswordForEmail(e.target.value)}
                  />
                </div>
              )}

              {emailOtpSent && (
                <div className="col-md-4">
                  <label className="form-label small fw-semibold" htmlFor="sec-email-otp">
                    6-digit verification code
                  </label>
                  <input
                    id="sec-email-otp"
                    type="text"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    maxLength={6}
                    required
                    className="av-input av-input-pill text-center fw-bold"
                    style={{ letterSpacing: '0.25em' }}
                    placeholder="000000"
                    value={emailOtpCode}
                    onChange={(e) => setEmailOtpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
                  />
                </div>
              )}

              <div className="col-md-3 d-flex gap-2">
                <button
                  type="submit"
                  disabled={savingEmail || (emailOtpSent && emailOtpCode.length !== 6)}
                  className="av-btn av-btn-aubergine btn-sm"
                >
                  {savingEmail ? 'Processing...' : emailOtpSent ? 'Verify & update' : 'Send code'}
                </button>
                {emailOtpSent && (
                  <button
                    type="button"
                    onClick={() => {
                      setEmailOtpSent(false);
                      setEmailOtpCode('');
                      setEmailError(null);
                    }}
                    className="av-btn av-btn-outline btn-sm"
                  >
                    Cancel
                  </button>
                )}
              </div>

              <div className="col-12">
                <ErrorBanner error={emailError} />
                {emailSuccess && (
                  <div className="alert alert-success py-2 small mb-0" role="status">
                    {emailSuccess}
                  </div>
                )}
              </div>
            </form>
          </div>
        </div>
      </div>
    </div>
  );
}
