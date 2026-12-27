import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi, CURRENT_TERMS_VERSION } from '../services/authApi.js';

export default function AccountSecurityPage() {
  const { user, isAdmin, refreshUser } = useAuth();
  const navigate = useNavigate();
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
  const [reauthEmailCode, setReauthEmailCode] = useState('');
  const [reauthCodeSent, setReauthCodeSent] = useState(false);
  const [sendingReauth, setSendingReauth] = useState(false);
  const [emailOtpCode, setEmailOtpCode] = useState('');
  const [emailOtpSent, setEmailOtpSent] = useState(false);
  const [savingEmail, setSavingEmail] = useState(false);
  const [emailError, setEmailError] = useState(null);
  const [emailSuccess, setEmailSuccess] = useState('');

  const [regenTotpCode, setRegenTotpCode] = useState('');
  const [regeneratingCodes, setRegeneratingCodes] = useState(false);
  const [newRecoveryCodes, setNewRecoveryCodes] = useState([]);
  const [copiedRecovery, setCopiedRecovery] = useState(false);
  const [mfaError, setMfaError] = useState(null);
  const [mfaSuccess, setMfaSuccess] = useState('');
  const [reenrollPassword, setReenrollPassword] = useState('');
  const [startingReenroll, setStartingReenroll] = useState(false);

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

  const handleSendReauthCode = async () => {
    setEmailError(null);
    setEmailSuccess('');
    setSendingReauth(true);
    try {
      const res = await authApi.requestEmailChangeReauth();
      setReauthCodeSent(true);
      setEmailSuccess(res?.message || 'Security code sent to your current email address.');
    } catch (err) {
      setEmailError(err);
    } finally {
      setSendingReauth(false);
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
        currentEmailCode: !user?.hasPassword ? reauthEmailCode.trim() || undefined : undefined,
      });
      setEmailOtpSent(true);
      setEmailOtpCode('');
      setReauthEmailCode('');
      setReauthCodeSent(false);
      setEmailSuccess(res?.message || 'Verification code sent to your new email address.');
    } catch (err) {
      setEmailError(err);
    } finally {
      setSavingEmail(false);
    }
  };

  const handleRegenerateRecoveryCodes = async (e) => {
    e.preventDefault();
    setMfaError(null);
    setMfaSuccess('');
    setNewRecoveryCodes([]);
    setRegeneratingCodes(true);
    try {
      const res = await authApi.adminRegenerateRecoveryCodes(regenTotpCode.trim());
      setNewRecoveryCodes(res?.recoveryCodes || []);
      setRegenTotpCode('');
      setMfaSuccess(res?.message || 'New recovery codes generated. Save them securely.');
    } catch (err) {
      setMfaError(err);
    } finally {
      setRegeneratingCodes(false);
    }
  };

  const handleStartMfaReenroll = async (e) => {
    e.preventDefault();
    setMfaError(null);
    setMfaSuccess('');
    setStartingReenroll(true);
    try {
      await authApi.adminStartMfaReenroll(reenrollPassword);
      setReenrollPassword('');
      navigate('/admin/login');
    } catch (err) {
      setMfaError(err);
    } finally {
      setStartingReenroll(false);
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

              {!emailOtpSent && !user?.hasPassword && (
                <div className="col-md-4">
                  <div className="d-flex align-items-center justify-content-between mb-1">
                    <label className="form-label small fw-semibold mb-0" htmlFor="sec-reauth-otp">
                      Current email code
                    </label>
                    <button
                      type="button"
                      disabled={sendingReauth}
                      onClick={handleSendReauthCode}
                      className="btn btn-link btn-sm p-0 fw-semibold text-decoration-none"
                      style={{ color: 'var(--av-aubergine)' }}
                    >
                      {sendingReauth ? 'Sending...' : reauthCodeSent ? 'Resend code' : 'Send security code'}
                    </button>
                  </div>
                  <input
                    id="sec-reauth-otp"
                    type="text"
                    inputMode="numeric"
                    maxLength={6}
                    required
                    className="av-input av-input-pill text-center fw-bold"
                    style={{ letterSpacing: '0.25em' }}
                    placeholder="000000"
                    value={reauthEmailCode}
                    onChange={(e) => setReauthEmailCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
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
                  disabled={
                    savingEmail ||
                    (emailOtpSent && emailOtpCode.length !== 6) ||
                    (!emailOtpSent && !user?.hasPassword && reauthEmailCode.length !== 6)
                  }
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
        {isAdmin && (
          <div className="col-12">
            <div className="av-card p-4">
              <h2 className="h6 fw-bold mb-1">Administrator MFA Management</h2>
              <p className="small text-muted mb-3">
                Regenerate single-use recovery codes with your current authenticator code, or start a password-verified authenticator re-enrollment.
              </p>
              <ErrorBanner error={mfaError} />
              {mfaSuccess && (
                <div className="alert alert-success py-2 small mb-3" role="status">
                  {mfaSuccess}
                </div>
              )}
              <div className="row g-4">
                <div className="col-lg-6">
                  <form onSubmit={handleRegenerateRecoveryCodes} className="d-flex flex-column gap-2">
                    <label htmlFor="admin-regen-totp" className="form-label small fw-semibold mb-0">
                      Regenerate recovery codes
                    </label>
                    <div className="d-flex flex-wrap gap-2">
                      <input
                        id="admin-regen-totp"
                        type="text"
                        inputMode="numeric"
                        maxLength={6}
                        required
                        className="av-input av-input-pill text-center fw-bold"
                        style={{ maxWidth: 160, letterSpacing: '0.25em' }}
                        placeholder="000000"
                        value={regenTotpCode}
                        onChange={(e) => setRegenTotpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
                      />
                      <button
                        type="submit"
                        disabled={regeneratingCodes || regenTotpCode.length !== 6}
                        className="av-btn av-btn-aubergine btn-sm"
                      >
                        {regeneratingCodes ? 'Generating...' : 'Regenerate Recovery Codes'}
                      </button>
                    </div>
                  </form>
                  {newRecoveryCodes.length > 0 && (
                    <div className="mt-3 p-3 rounded-3 border bg-light">
                      <div className="d-flex justify-content-between align-items-center mb-2 small">
                        <strong className="text-dark">Save these codes now (shown once)</strong>
                        <button
                          type="button"
                          onClick={async () => {
                            try {
                              await navigator.clipboard.writeText(newRecoveryCodes.join('\n'));
                              setCopiedRecovery(true);
                              setTimeout(() => setCopiedRecovery(false), 2000);
                            } catch {
                              // Clipboard API may be unavailable in restricted contexts
                            }
                          }}
                          className="btn btn-link btn-sm p-0 fw-semibold text-decoration-none"
                          style={{ color: 'var(--av-aubergine)' }}
                        >
                          {copiedRecovery ? 'Copied!' : 'Copy all'}
                        </button>
                      </div>
                      <div className="row g-1 small font-monospace">
                        {newRecoveryCodes.map((code) => (
                          <div key={code} className="col-6"><code>{code}</code></div>
                        ))}
                      </div>
                    </div>
                  )}
                </div>
                <div className="col-lg-6">
                  <form onSubmit={handleStartMfaReenroll} className="d-flex flex-column gap-2">
                    <label htmlFor="admin-reenroll-password" className="form-label small fw-semibold mb-0">
                      Re-enroll authenticator app
                    </label>
                    <p className="small text-muted mb-1">
                      Confirm your password to reset your authenticator key and scan a fresh QR code on the Admin Login page.
                    </p>
                    <div className="d-flex flex-wrap gap-2">
                      <input
                        id="admin-reenroll-password"
                        type="password"
                        required
                        className="av-input av-input-pill"
                        style={{ maxWidth: 240 }}
                        placeholder="Current admin password"
                        value={reenrollPassword}
                        onChange={(e) => setReenrollPassword(e.target.value)}
                      />
                      <button
                        type="submit"
                        disabled={startingReenroll || !reenrollPassword}
                        className="av-btn av-btn-outline btn-sm text-danger"
                      >
                        {startingReenroll ? 'Starting...' : 'Re-Enroll Authenticator App'}
                      </button>
                    </div>
                  </form>
                </div>
              </div>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

// Provides password setup, terms acceptance, re-authenticated email changes, and admin MFA management.
