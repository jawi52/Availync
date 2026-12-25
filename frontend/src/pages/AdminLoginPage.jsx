import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { authApi } from '../services/authApi.js';

export default function AdminLoginPage() {
  const { refreshUser, isAuthenticated, isAdmin } = useAuth();
  const navigate = useNavigate();

  const [step, setStep] = useState('credentials'); // credentials | mfa_setup | mfa_verify | recovery_codes
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [setupToken, setSetupToken] = useState('');
  const [mfaSetupInfo, setMfaSetupInfo] = useState(null);
  const [totpCode, setTotpCode] = useState('');
  const [useRecovery, setUseRecovery] = useState(false);
  const [recoveryCode, setRecoveryCode] = useState('');
  const [recoveryCodes, setRecoveryCodes] = useState([]);
  const [rememberMe, setRememberMe] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);

  if (isAuthenticated && isAdmin && step === 'credentials') {
    return (
      <div className="container py-5 av-page-enter" style={{ maxWidth: 460 }}>
        <div className="av-card p-4 text-center">
          <h1 className="h4 fw-bold mb-2">Admin session active</h1>
          <p className="small text-muted mb-3">You are already signed in as an administrator with verified MFA.</p>
          <Link to="/admin" className="av-btn av-btn-aubergine av-btn-press">
            Open Admin Dashboard
          </Link>
        </div>
      </div>
    );
  }

  const handleCredentialsSubmit = async (e) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      const res = await authApi.adminLogin({ email: email.trim(), password });
      if (res?.status === 'mfa_setup_required') {
        const token = res.setupToken;
        setSetupToken(token);
        const setup = await authApi.adminMfaSetup(token);
        setMfaSetupInfo(setup);
        setStep('mfa_setup');
      } else if (res?.status === 'mfa_required') {
        setStep('mfa_verify');
      } else {
        setError('Unexpected admin authentication response.');
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleConfirmSetup = async (e) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      const res = await authApi.adminMfaConfirm({
        code: totpCode.trim(),
        setupToken,
      });
      setRecoveryCodes(res?.recoveryCodes || []);
      await refreshUser();
      setStep('recovery_codes');
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  const handleVerifyMfa = async (e) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      await authApi.adminMfaVerify({
        code: useRecovery ? null : totpCode.trim(),
        recoveryCode: useRecovery ? recoveryCode.trim() : null,
        rememberMe,
      });
      const me = await refreshUser();
      if (me?.roles?.some((r) => r.toLowerCase() === 'admin')) {
        navigate('/admin', { replace: true });
      } else {
        setError('Administrator privileges could not be verified.');
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 480 }}>
      <div
        className="bg-white p-4 p-md-5"
        style={{
          border: '1px solid var(--av-border)',
          borderRadius: '12px',
          boxShadow: '0 18px 46px rgba(19, 46, 38, 0.14)',
        }}
      >
        <div className="text-center mb-4">
          <span className="av-tag av-tag-aubergine mb-2">Restricted Portal</span>
          <h1 className="h3 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
            Administrator Sign In
          </h1>
          <p className="small text-muted mb-0">
            Requires an authorized Admin account and TOTP multi-factor authentication.
          </p>
        </div>

        {step === 'credentials' && (
          <form onSubmit={handleCredentialsSubmit} className="d-flex flex-column gap-3">
            <div>
              <label htmlFor="admin-email" className="form-label small fw-semibold">
                Administrator email
              </label>
              <input
                id="admin-email"
                type="email"
                required
                className="av-input av-input-pill"
                placeholder="admin@availync.app"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
              />
            </div>
            <div>
              <label htmlFor="admin-password" className="form-label small fw-semibold">
                Password
              </label>
              <input
                id="admin-password"
                type="password"
                required
                className="av-input av-input-pill"
                placeholder="Password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
              />
            </div>

            <ErrorBanner error={error} />

            <button
              type="submit"
              disabled={loading}
              className="av-btn av-btn-aubergine av-btn-press w-100 mt-2"
            >
              {loading ? 'Verifying...' : 'Continue to MFA'}
            </button>
          </form>
        )}

        {step === 'mfa_setup' && mfaSetupInfo && (
          <form onSubmit={handleConfirmSetup} className="d-flex flex-column gap-3">
            <div className="alert alert-info small mb-0">
              <strong>First-time MFA enrollment required.</strong> Add this key in Google Authenticator, Microsoft Authenticator, or Authy, then enter the 6-digit code.
            </div>
            <div className="p-3 rounded-3 border bg-light small">
              <div className="text-muted mb-1">Authenticator secret key</div>
              <code className="fw-bold text-dark d-block" style={{ wordBreak: 'break-all' }}>
                {mfaSetupInfo.sharedKey}
              </code>
              <div className="text-muted mt-2 mb-1">OTPAuth URI</div>
              <code className="small text-break d-block">{mfaSetupInfo.authenticatorUri}</code>
            </div>
            <div>
              <label htmlFor="admin-setup-code" className="form-label small fw-semibold">
                6-digit verification code
              </label>
              <input
                id="admin-setup-code"
                type="text"
                inputMode="numeric"
                required
                maxLength={8}
                className="av-input av-input-pill"
                placeholder="123456"
                value={totpCode}
                onChange={(e) => setTotpCode(e.target.value)}
              />
            </div>
            <ErrorBanner error={error} />
            <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press w-100">
              {loading ? 'Confirming MFA...' : 'Enable MFA & Sign In'}
            </button>
          </form>
        )}

        {step === 'mfa_verify' && (
          <form onSubmit={handleVerifyMfa} className="d-flex flex-column gap-3">
            <div className="alert alert-info small mb-0">
              <strong>Authenticator app required.</strong> Enter the 6-digit code from Google Authenticator, Microsoft Authenticator, or Authy (or switch to a saved recovery code). Admin MFA codes are <strong>not sent by email</strong>.
            </div>
            {!useRecovery ? (
              <div>
                <label htmlFor="admin-totp-code" className="form-label small fw-semibold">
                  Authenticator 6-digit code
                </label>
                <input
                  id="admin-totp-code"
                  type="text"
                  inputMode="numeric"
                  required
                  maxLength={8}
                  className="av-input av-input-pill"
                  placeholder="123456"
                  value={totpCode}
                  onChange={(e) => setTotpCode(e.target.value)}
                />
              </div>
            ) : (
              <div>
                <label htmlFor="admin-recovery-code" className="form-label small fw-semibold">
                  Recovery code
                </label>
                <input
                  id="admin-recovery-code"
                  type="text"
                  required
                  className="av-input av-input-pill"
                  placeholder="Enter one of your saved recovery codes"
                  value={recoveryCode}
                  onChange={(e) => setRecoveryCode(e.target.value)}
                />
              </div>
            )}

            <div className="d-flex align-items-center justify-content-between small">
              <label className="d-flex align-items-center gap-2 text-muted" style={{ cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  className="form-check-input mt-0"
                  checked={rememberMe}
                  onChange={(e) => setRememberMe(e.target.checked)}
                />
                <span>Remember session</span>
              </label>
              <button
                type="button"
                onClick={() => {
                  setUseRecovery((v) => !v);
                  setError(null);
                }}
                className="btn btn-link btn-sm p-0 fw-semibold"
                style={{ color: 'var(--av-aubergine)' }}
              >
                {useRecovery ? 'Use authenticator code' : 'Use a recovery code'}
              </button>
            </div>

            <ErrorBanner error={error} />

            <button type="submit" disabled={loading} className="av-btn av-btn-aubergine av-btn-press w-100">
              {loading ? 'Verifying MFA...' : 'Verify & Open Admin'}
            </button>
          </form>
        )}

        {step === 'recovery_codes' && (
          <div className="d-flex flex-column gap-3">
            <div className="alert alert-success small mb-0">
              <strong>MFA Enabled.</strong> Save these one-time recovery codes offline before continuing:
            </div>
            <div className="p-3 rounded-3 border bg-light">
              <div className="row g-2 small font-monospace">
                {recoveryCodes.map((code) => (
                  <div key={code} className="col-6">
                    <code>{code}</code>
                  </div>
                ))}
              </div>
            </div>
            <button
              type="button"
              onClick={() => navigate('/admin', { replace: true })}
              className="av-btn av-btn-aubergine av-btn-press w-100"
            >
              Continue to Admin Dashboard
            </button>
          </div>
        )}
      </div>

      <div className="text-center small text-muted mt-3">
        <Link to="/login" className="fw-semibold" style={{ color: 'var(--av-aubergine)' }}>
          &larr; Customer &amp; Provider Login
        </Link>
      </div>
    </div>
  );
}
