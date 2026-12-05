import { Link } from 'react-router-dom';

function StatusPageShell({ code, title, description, actionLabel = 'Back to home', actionTo = '/' }) {
  return (
    <div className="container py-5 text-center av-page-enter" style={{ maxWidth: 560 }}>
      <div className="av-card p-4 p-md-5 av-page-enter">
        <div className="av-badge av-badge-aubergine mb-3">{code}</div>
        <h1 className="av-serif-heading h2 mb-2" style={{ color: 'var(--av-dark)' }}>{title}</h1>
        <p className="text-muted small mb-4">{description}</p>
        <div className="d-flex justify-content-center gap-2 flex-wrap">
          <Link to={actionTo} className="av-btn av-btn-aubergine av-btn-press">
            {actionLabel}
          </Link>
          <Link to="/search" className="av-btn av-btn-outline av-btn-press">
            Search pros
          </Link>
        </div>
      </div>
    </div>
  );
}

export function NotFoundPage() {
  return (
    <StatusPageShell
      code="404"
      title="Page not found"
      description="The page you requested does not exist or may have been moved."
    />
  );
}

export function ForbiddenPage() {
  return (
    <StatusPageShell
      code="403"
      title="Access denied"
      description="You do not have permission to view this page with your current account role."
    />
  );
}

export function ServerErrorPage() {
  return (
    <StatusPageShell
      code="500"
      title="Something went wrong"
      description="An unexpected server error occurred. Please try again shortly."
    />
  );
}

export function ServiceUnavailablePage() {
  return (
    <StatusPageShell
      code="503"
      title="Service temporarily unavailable"
      description="The service is waking up or undergoing maintenance. Please retry in a few moments."
    />
  );
}

export function OfflinePage() {
  return (
    <StatusPageShell
      code="Offline"
      title="You appear to be offline"
      description="Check your internet connection and reload the page to reconnect to Availync."
    />
  );
}
