import { useEffect, useState } from 'react';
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
  const [qrImageError, setQrImageError] = useState(false);
  const [qrReloadMessage, setQrReloadMessage] = useState('');
  const [qrReloading, setQrReloading] = useState(false);
  const [setupExpired, setSetupExpired] = useState(false);
  const [totpCode, setTotpCode] = useState('');
  const [useRecovery, setUseRecovery] = useState(false);
  const [recoveryCode, setRecoveryCode] = useState('');
  const [recoveryCodes, setRecoveryCodes] = useState([]);
  const [rememberMe, setRememberMe] = useState(false);
  const [copiedKey, setCopiedKey] = useState(false);
  const [copiedCodes, setCopiedCodes] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);

  // Restore an active MFA enrollment screen across page refresh using the HttpOnly setup cookie.
  // Never stores TOTP secrets or setup tokens in localStorage or sessionStorage.
  useEffect(() => {
    if (isAuthenticated && isAdmin) return undefined;
    let cancelled = false;
    authApi
      .adminMfaSetupStatus()
      .then((status) => {
        if (cancelled || !status?.hasActiveSetup) return null;
        return authApi.adminMfaSetup();
      })
      .then((setup) => {
        if (cancelled || !setup?.qrCodeDataUrl) return;
        if (setup.setupToken) setSetupToken(setup.setupToken);
        setMfaSetupInfo(setup);
        setQrImageError(false);
        setSetupExpired(false);
        setStep('mfa_setup');
      })
      .catch(() => {
      });
    return () => {
      cancelled = true;
    };
  }, [isAuthenticated, isAdmin]);

  const handleRestartEnrollment = () => {
    setStep('credentials');
    setSetupToken('');
    setMfaSetupInfo(null);
    setQrImageError(false);
    setQrReloadMessage('');
    setSetupExpired(false);
    setTotpCode('');
    setError(null);
  };

  const handleShowQrAgain = async () => {
    setError(null);
    setQrReloadMessage('');
    setQrReloading(true);
    try {
      const setup = await authApi.adminMfaSetup(setupToken || undefined);
      if (setup?.setupToken) setSetupToken(setup.setupToken);
      setMfaSetupInfo(setup);
      setQrImageError(false);
      setSetupExpired(false);
      setQrReloadMessage('QR code reloaded using your current setup key.');
    } catch (err) {
      if (err?.status === 401 || err?.data?.error === 'setup_token_expired') {
        setSetupExpired(true);
      }
      setError(err);
    } finally {
      setQrReloading(false);
    }
  };

  const handleCopyText = async (text, onDone) => {
    try {
      await navigator.clipboard.writeText(text);
      onDone(true);
      setTimeout(() => onDone(false), 2000);
    } catch {
      // Clipboard API may be unavailable in restricted browser contexts
    }
  };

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
        const token = res.setupToken || '';
        setSetupToken(token);
        setSetupExpired(false);
        setQrImageError(false);
        setQrReloadMessage('');
        const setup = await authApi.adminMfaSetup(token || undefined);
        if (setup?.setupToken) setSetupToken(setup.setupToken);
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
    setQrReloadMessage('');
    setLoading(true);
    try {
      const res = await authApi.adminMfaConfirm({
        code: totpCode.trim(),
        setupToken: setupToken || undefined,
      });
      setRecoveryCodes(res?.recoveryCodes || []);
      setSetupToken('');
      setTotpCode('');
      await refreshUser();
      setStep('recovery_codes');
    } catch (err) {
      if (err?.status === 401 || err?.data?.error === 'setup_token_expired') {
        setSetupExpired(true);
      }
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
            {step === 'mfa_setup'
              ? 'Secure Your Administrator Account'
              : step === 'recovery_codes'
                ? 'Save Your Recovery Codes'
                : 'Administrator Sign In'}
          </h1>
          <p className="small text-muted mb-0">
            {step === 'mfa_setup'
              ? 'Set up an authenticator app (Google Authenticator, Microsoft Authenticator, or 2FAS) to protect your admin account.'
              : step === 'recovery_codes'
                ? 'Authenticator enrollment is complete. Store these one-time recovery codes offline before continuing.'
                : 'Requires an authorized Admin account and authenticator-app TOTP verification.'}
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
              <strong>Step 1:</strong> Open Google Authenticator &rarr; Add account &rarr; Scan QR code. (Also works with Microsoft Authenticator or 2FAS. Codes are generated locally in the app, not sent by email.)
            </div>

            <div className="text-center p-3 rounded-3 border bg-white">
              {mfaSetupInfo.qrCodeDataUrl && !qrImageError ? (
                <img
                  data-testid="admin-mfa-qr-image"
                  src={mfaSetupInfo.qrCodeDataUrl}
                  alt="Scan this QR code with Google Authenticator"
                  width={240}
                  height={240}
                  className="img-fluid d-block mx-auto bg-white"
                  style={{ width: '100%', maxWidth: 240, height: 'auto', imageRendering: 'pixelated' }}
                  onLoad={() => setQrImageError(false)}
                  onError={() => setQrImageError(true)}
                />
              ) : (
                <div className="alert alert-warning small mb-0" role="alert" data-testid="admin-mfa-qr-fallback">
                  The QR code image could not be displayed. Click <strong>Show QR Code Again</strong> below, or enter the manual setup key in your authenticator app.
                </div>
              )}
              <div className="small text-muted mt-2">
                Issuer: <strong className="text-dark">{mfaSetupInfo.issuer || 'Availync'}</strong>
                {mfaSetupInfo.accountEmail ? (
                  <>
                    {' · '}Account: <strong className="text-dark text-break">{mfaSetupInfo.accountEmail}</strong>
                  </>
                ) : null}
              </div>
              <div className="mt-3 d-flex justify-content-center">
                <button
                  type="button"
                  data-testid="show-qr-again-btn"
                  disabled={qrReloading}
                  onClick={handleShowQrAgain}
                  className="av-btn av-btn-outline btn-sm px-3"
                >
                  {qrReloading ? 'Reloading QR...' : 'Show QR Code Again'}
                </button>
              </div>
              {qrReloadMessage && (
                <div className="small text-success mt-2" role="status" data-testid="show-qr-again-status">
                  {qrReloadMessage}
                </div>
              )}
            </div>

            <div className="p-3 rounded-3 border bg-light small">
              <div className="d-flex align-items-center justify-content-between gap-2 mb-1">
                <span className="text-muted fw-semibold">Can&apos;t scan? Enter setup key manually</span>
                <button
                  type="button"
                  onClick={() => handleCopyText(mfaSetupInfo.sharedKey.replace(/\s+/g, ''), setCopiedKey)}
                  className="btn btn-link btn-sm p-0 fw-semibold text-decoration-none"
                  style={{ color: 'var(--av-aubergine)' }}
                >
                  {copiedKey ? 'Copied!' : 'Copy key'}
                </button>
              </div>
              <code
                data-testid="admin-mfa-manual-key"
                className="fw-bold text-dark d-block fs-6"
                style={{ wordBreak: 'break-all', letterSpacing: '0.06em' }}
              >
                {mfaSetupInfo.sharedKey}
              </code>
            </div>

            <div>
              <label htmlFor="admin-setup-code" className="form-label small fw-semibold">
                Step 2: Enter the 6-digit code from your authenticator app
              </label>
              <input
                id="admin-setup-code"
                type="text"
                inputMode="numeric"
                autoComplete="one-time-code"
                required
                maxLength={6}
                className="av-input av-input-pill text-center fw-bold fs-5"
                style={{ letterSpacing: '0.32em' }}
                placeholder="000000"
                value={totpCode}
                onChange={(e) => setTotpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
              />
            </div>

            <ErrorBanner error={error} />

            {setupExpired ? (
              <button
                type="button"
                data-testid="admin-mfa-restart-btn"
                onClick={handleRestartEnrollment}
                className="av-btn av-btn-outline av-btn-press w-100"
              >
                Sign in again
              </button>
            ) : null}

            <button
              type="submit"
              disabled={loading || setupExpired || totpCode.length !== 6}
              className="av-btn av-btn-aubergine av-btn-press w-100"
            >
              {loading ? 'Verifying code...' : 'Verify and Continue'}
            </button>
          </form>
        )}

        {step === 'mfa_verify' && (
          <form onSubmit={handleVerifyMfa} className="d-flex flex-column gap-3">
            <div className="alert alert-info small mb-0">
              <strong>Authenticator app required.</strong> Enter the 6-digit code from your authenticator app (such as Google Authenticator, Microsoft Authenticator, or 2FAS) or use a saved recovery code. Codes are <strong>not sent by email</strong>.
            </div>
            {!useRecovery ? (
              <div>
                <label htmlFor="admin-totp-code" className="form-label small fw-semibold">
                  Enter the 6-digit code from your authenticator app
                </label>
                <input
                  id="admin-totp-code"
                  type="text"
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  required
                  maxLength={6}
                  className="av-input av-input-pill text-center fw-bold fs-5"
                  style={{ letterSpacing: '0.32em' }}
                  placeholder="000000"
                  value={totpCode}
                  onChange={(e) => setTotpCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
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
              <strong>MFA Enrollment Complete.</strong> Save these 10 single-use recovery codes offline in a password manager or printed copy. They are shown <strong>only once</strong> and can be used if you lose access to your authenticator app.
            </div>
            <div className="p-3 rounded-3 border bg-light">
              <div className="d-flex justify-content-end mb-2">
                <button
                  type="button"
                  onClick={() => handleCopyText(recoveryCodes.join('\n'), setCopiedCodes)}
                  className="btn btn-link btn-sm p-0 fw-semibold text-decoration-none"
                  style={{ color: 'var(--av-aubergine)' }}
                >
                  {copiedCodes ? 'Copied!' : 'Copy all codes'}
                </button>
              </div>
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

// Drives administrator sign-in, setup-status restoration, QR-based TOTP enrollment, recovery codes, and MFA verification.
