export function LoadingState({ message = 'Loading...' }) {
  return (
    <div className="av-card p-4 text-center my-3" role="status" aria-live="polite">
      <div className="spinner-border spinner-border-sm me-2" style={{ color: 'var(--av-aubergine)' }} />
      <span className="text-muted fw-medium">{message}</span>
    </div>
  );
}

export function ErrorBanner({ error, onRetry = null }) {
  if (!error) return null;
  const msg = typeof error === 'string' ? error : error.message || 'Something went wrong.';
  return (
    <div
      className="av-card p-3 my-3 d-flex align-items-center justify-content-between gap-3"
      style={{ backgroundColor: 'var(--av-danger-soft)', borderColor: '#F5C2C0', color: 'var(--av-danger)' }}
      role="alert"
    >
      <div className="small fw-medium">{msg}</div>
      {onRetry && (
        <button type="button" className="av-btn av-btn-outline av-btn-press btn-sm py-1 px-3" onClick={onRetry}>
          Retry
        </button>
      )}
    </div>
  );
}

export function EmptyState({ title, description, action = null }) {
  return (
    <div className="av-card p-4 p-md-5 text-center my-3">
      <h3 className="h5 fw-bold mb-2">{title}</h3>
      {description && <p className="text-muted mb-3 mx-auto" style={{ maxWidth: 460 }}>{description}</p>}
      {action}
    </div>
  );
}
