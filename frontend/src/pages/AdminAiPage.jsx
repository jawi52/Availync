import { useCallback, useEffect, useState } from 'react';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { adminApi } from '../services/adminApi.js';

export default function AdminAiPage() {
  const [status, setStatus] = useState(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState(null);
  const [successMsg, setSuccessMsg] = useState('');

  const [preferredProvider, setPreferredProvider] = useState('Gemini');
  const [autoFallbackEnabled, setAutoFallbackEnabled] = useState(true);
  const [dailyTokenBudget, setDailyTokenBudget] = useState('');
  const [monthlyTokenBudget, setMonthlyTokenBudget] = useState('');
  const [dailySpendLimitUsd, setDailySpendLimitUsd] = useState('');
  const [monthlySpendLimitUsd, setMonthlySpendLimitUsd] = useState('');
  const [hardStopOnBudgetExceeded, setHardStopOnBudgetExceeded] = useState(true);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await adminApi.getAiStatus();
      setStatus(data);
      if (data?.health?.preferredProvider) {
        setPreferredProvider(data.health.preferredProvider);
      }
      if (typeof data?.health?.autoFallbackEnabled === 'boolean') {
        setAutoFallbackEnabled(data.health.autoFallbackEnabled);
      }
      const cfg = data?.usage?.budgetConfig;
      if (cfg) {
        setDailyTokenBudget(String(cfg.dailyTokenBudget ?? ''));
        setMonthlyTokenBudget(String(cfg.monthlyTokenBudget ?? ''));
        setDailySpendLimitUsd(cfg.dailySpendLimitUsd != null ? String(cfg.dailySpendLimitUsd) : '');
        setMonthlySpendLimitUsd(cfg.monthlySpendLimitUsd != null ? String(cfg.monthlySpendLimitUsd) : '');
        if (typeof cfg.hardStopOnBudgetExceeded === 'boolean') {
          setHardStopOnBudgetExceeded(cfg.hardStopOnBudgetExceeded);
        }
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      load();
    }, 0);
    return () => clearTimeout(id);
  }, [load]);

  const handleSaveRouting = async (e) => {
    e.preventDefault();
    setSaving(true);
    setError(null);
    setSuccessMsg('');
    try {
      await adminApi.updateAiConfig({
        preferredProvider,
        autoFallbackEnabled,
        dailyTokenBudget: dailyTokenBudget !== '' ? Number(dailyTokenBudget) : null,
        monthlyTokenBudget: monthlyTokenBudget !== '' ? Number(monthlyTokenBudget) : null,
        dailySpendLimitUsd: dailySpendLimitUsd !== '' ? Number(dailySpendLimitUsd) : null,
        monthlySpendLimitUsd: monthlySpendLimitUsd !== '' ? Number(monthlySpendLimitUsd) : null,
        hardStopOnBudgetExceeded,
      });
      setSuccessMsg(`AI routing & budget controls saved (primary ${preferredProvider}, auto-fallback ${autoFallbackEnabled ? 'enabled' : 'disabled'}).`);
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setSaving(false);
    }
  };

  const health = status?.health;
  const usage = status?.usage;

  return (
    <div className="av-page-enter">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            AI Provider &amp; Usage Management
          </h1>
          <p className="text-muted small mb-0">
            Configure Gemini / Groq provider routing, monitor circuit breakers, and review token &amp; budget controls.
          </p>
        </div>
        <button type="button" onClick={load} disabled={loading} className="av-btn av-btn-outline btn-sm">
          Refresh status
        </button>
      </div>

      {loading && <LoadingState message="Loading AI status..." />}
      <ErrorBanner error={error} onRetry={load} />
      {successMsg && (
        <div className="alert alert-success py-2 small" role="status">
          {successMsg}
        </div>
      )}

      {!loading && status && (
        <div className="d-flex flex-column gap-4">
          <div className="row g-3">
            <div className="col-md-4">
              <div className="av-card p-4 h-100">
                <div className="small text-muted mb-1">Active Effective Provider</div>
                <div className="h4 fw-bold mb-1" style={{ color: 'var(--av-aubergine)' }}>
                  {health?.activeProvider || 'Unknown'}
                </div>
                <div className="small text-muted">
                  Configured primary: <strong>{health?.preferredProvider}</strong> · Auto-fallback:{' '}
                  <strong>{health?.autoFallbackEnabled ? 'On' : 'Off'}</strong>
                </div>
              </div>
            </div>

            <div className="col-md-4">
              <div className="av-card p-4 h-100">
                <div className="d-flex justify-content-between align-items-center mb-1">
                  <span className="fw-bold small">Google Gemini (Primary)</span>
                  <span className={`av-tag ${health?.gemini?.available ? 'av-tag-success' : 'av-tag-danger'}`}>
                    {health?.gemini?.available ? 'Available' : 'Unavailable'}
                  </span>
                </div>
                <div className="small text-muted mb-1">Model: {health?.gemini?.model}</div>
                <div className="small text-muted">
                  Configured: {health?.gemini?.configured ? 'Yes' : 'No'} · Circuit breaker:{' '}
                  {health?.geminiInCooldown ? 'Cooling down' : 'Closed'}
                </div>
                <div className="small text-muted mt-1">{health?.gemini?.statusMessage}</div>
              </div>
            </div>

            <div className="col-md-4">
              <div className="av-card p-4 h-100">
                <div className="d-flex justify-content-between align-items-center mb-1">
                  <span className="fw-bold small">Groq Cloud (Fallback)</span>
                  <span className={`av-tag ${health?.groq?.available ? 'av-tag-success' : 'av-tag-amber'}`}>
                    {health?.groq?.available ? 'Available' : 'Unavailable'}
                  </span>
                </div>
                <div className="small text-muted mb-1">Model: {health?.groq?.model}</div>
                <div className="small text-muted">
                  Configured: {health?.groq?.configured ? 'Yes' : 'No'} · Circuit breaker:{' '}
                  {health?.groqInCooldown ? 'Cooling down' : 'Closed'}
                </div>
                <div className="small text-muted mt-1">{health?.groq?.statusMessage}</div>
              </div>
            </div>
          </div>

          <div className="row g-4">
            <div className="col-lg-5">
              <div className="av-card p-4 h-100">
                <h2 className="h6 fw-bold mb-3">Provider Routing Controls</h2>
                <form onSubmit={handleSaveRouting} className="d-flex flex-column gap-3">
                  <div>
                    <label htmlFor="ai-primary-select" className="form-label small fw-semibold">
                      Preferred primary provider
                    </label>
                    <select
                      id="ai-primary-select"
                      className="form-select av-select av-input-pill"
                      value={preferredProvider}
                      onChange={(e) => setPreferredProvider(e.target.value)}
                    >
                      <option value="Gemini">Google Gemini (Default Primary)</option>
                      <option value="Groq">Groq Cloud</option>
                    </select>
                  </div>

                  <label className="d-flex align-items-center gap-2 small" style={{ cursor: 'pointer' }}>
                    <input
                      type="checkbox"
                      className="form-check-input mt-0"
                      checked={autoFallbackEnabled}
                      onChange={(e) => setAutoFallbackEnabled(e.target.checked)}
                    />
                    <span>Enable automatic fallback on recoverable provider errors</span>
                  </label>

                  <div className="row g-2 pt-2 border-top">
                    <div className="col-6">
                      <label htmlFor="ai-daily-token-budget" className="form-label small fw-semibold mb-1">
                        Daily token limit
                      </label>
                      <input
                        id="ai-daily-token-budget"
                        type="number"
                        min="0"
                        className="form-control form-control-sm"
                        value={dailyTokenBudget}
                        onChange={(e) => setDailyTokenBudget(e.target.value)}
                      />
                    </div>
                    <div className="col-6">
                      <label htmlFor="ai-monthly-token-budget" className="form-label small fw-semibold mb-1">
                        Monthly token limit
                      </label>
                      <input
                        id="ai-monthly-token-budget"
                        type="number"
                        min="0"
                        className="form-control form-control-sm"
                        value={monthlyTokenBudget}
                        onChange={(e) => setMonthlyTokenBudget(e.target.value)}
                      />
                    </div>
                    <div className="col-6">
                      <label htmlFor="ai-daily-spend-limit" className="form-label small fw-semibold mb-1">
                        Daily spend cap (USD)
                      </label>
                      <input
                        id="ai-daily-spend-limit"
                        type="number"
                        min="0"
                        step="0.25"
                        className="form-control form-control-sm"
                        value={dailySpendLimitUsd}
                        onChange={(e) => setDailySpendLimitUsd(e.target.value)}
                      />
                    </div>
                    <div className="col-6">
                      <label htmlFor="ai-monthly-spend-limit" className="form-label small fw-semibold mb-1">
                        Monthly spend cap (USD)
                      </label>
                      <input
                        id="ai-monthly-spend-limit"
                        type="number"
                        min="0"
                        step="1"
                        className="form-control form-control-sm"
                        value={monthlySpendLimitUsd}
                        onChange={(e) => setMonthlySpendLimitUsd(e.target.value)}
                      />
                    </div>
                  </div>

                  <label className="d-flex align-items-center gap-2 small" style={{ cursor: 'pointer' }}>
                    <input
                      type="checkbox"
                      className="form-check-input mt-0"
                      checked={hardStopOnBudgetExceeded}
                      onChange={(e) => setHardStopOnBudgetExceeded(e.target.checked)}
                    />
                    <span>Enforce hard stop when budget or SQL persistence check fails</span>
                  </label>

                  <button type="submit" disabled={saving} className="av-btn av-btn-aubergine btn-sm align-self-start">
                    {saving ? 'Applying...' : 'Save AI configuration'}
                  </button>
                </form>
              </div>
            </div>

            <div className="col-lg-7">
              <div className="av-card p-4 h-100">
                <div className="d-flex justify-content-between align-items-center mb-3">
                  <h2 className="h6 fw-bold mb-0">Usage, Rate Limits &amp; Budget</h2>
                  <span className="av-tag av-tag-cream" style={{ fontSize: '0.72rem' }}>
                    Store: {usage?.persistenceMode || 'InMemory'}
                  </span>
                </div>

                {usage?.budgetHardStopped && (
                  <div className="alert alert-danger py-2 small">
                    <strong>Hard Budget Stop Active:</strong> {usage.budgetStatusMessage}
                  </div>
                )}
                {!usage?.budgetHardStopped && usage?.budgetWarningActive && (
                  <div className="alert alert-warning py-2 small">
                    <strong>Budget Warning:</strong> {usage.budgetStatusMessage}
                  </div>
                )}

                <div className="row g-3 small">
                  <div className="col-sm-6">
                    <div className="p-3 rounded-3 border">
                      <div className="text-muted">Daily Tokens</div>
                      <div className="fw-bold fs-5">{(usage?.dailyTokensUsed ?? 0).toLocaleString()}</div>
                      <div className="text-muted">
                        Est. Cost:{' '}
                        {usage?.dailyEstimatedCostUsd != null
                          ? `$${usage.dailyEstimatedCostUsd.toFixed(4)}`
                          : 'Unavailable'}
                      </div>
                    </div>
                  </div>
                  <div className="col-sm-6">
                    <div className="p-3 rounded-3 border">
                      <div className="text-muted">Monthly Tokens</div>
                      <div className="fw-bold fs-5">{(usage?.monthlyTokensUsed ?? 0).toLocaleString()}</div>
                      <div className="text-muted">
                        Fallbacks: {usage?.totalFallbacks ?? 0} · Rate-limited: {usage?.totalRateLimitEvents ?? 0}
                      </div>
                    </div>
                  </div>
                  <div className="col-sm-6">
                    <div className="p-2 rounded-3 bg-light">
                      <strong>Gemini:</strong> {usage?.gemini?.requests ?? 0} reqs ·{' '}
                      {(usage?.gemini?.inputTokens ?? 0) + (usage?.gemini?.outputTokens ?? 0)} tokens ·{' '}
                      {usage?.gemini?.failures ?? 0} failures
                    </div>
                  </div>
                  <div className="col-sm-6">
                    <div className="p-2 rounded-3 bg-light">
                      <strong>Groq:</strong> {usage?.groq?.requests ?? 0} reqs ·{' '}
                      {(usage?.groq?.inputTokens ?? 0) + (usage?.groq?.outputTokens ?? 0)} tokens ·{' '}
                      {usage?.groq?.failures ?? 0} failures
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
