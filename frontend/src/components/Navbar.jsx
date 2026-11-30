import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { getInitials } from '../utils/formatters.js';

export default function Navbar() {
  const { user, isAuthenticated, isAdmin, hasProviderProfile, logout } = useAuth();
  const { unreadNotifications, unreadMessages } = useRealtime();
  const navigate = useNavigate();

  const handleLogout = async () => {
    await logout();
    navigate('/');
  };

  const dashboardHref = isAdmin ? '/admin' : hasProviderProfile ? '/provider/dashboard' : '/customer/dashboard';

  return (
    <header className="av-navbar">
      <div className="container d-flex align-items-center justify-content-between gap-3">
        <Link to="/" className="av-brand-wordmark">
          Availync
        </Link>

        <nav className="d-flex align-items-center gap-3 gap-md-4 flex-wrap" aria-label="Primary navigation">
          <Link to="/explore" className="fw-medium text-decoration-none" style={{ fontSize: '0.92rem' }}>
            Explore
          </Link>
          <Link to="/team-builder" className="fw-medium text-decoration-none" style={{ fontSize: '0.92rem' }}>
            Build a team
          </Link>
          <Link to="/provider/onboarding" className="fw-medium text-decoration-none" style={{ fontSize: '0.92rem' }}>
            Join as a pro
          </Link>

          {isAuthenticated ? (
            <>
              <Link to={dashboardHref} className="fw-semibold text-decoration-none" style={{ fontSize: '0.92rem', color: 'var(--av-aubergine)' }}>
                Dashboard
              </Link>
              <Link
                to="/notifications"
                className="position-relative d-inline-flex align-items-center justify-content-center p-1 text-decoration-none"
                style={{ color: 'var(--av-dark)' }}
                aria-label={`Notifications (${unreadNotifications} unread)`}
                title="Notifications"
              >
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9" />
                  <path d="M13.73 21a2 2 0 0 1-3.46 0" />
                </svg>
                {unreadNotifications > 0 && (
                  <span
                    className="position-absolute top-0 start-100 translate-middle badge rounded-pill"
                    style={{ backgroundColor: 'var(--av-coral)', color: '#fff', fontSize: '0.68rem' }}
                  >
                    {unreadNotifications > 99 ? '99+' : unreadNotifications}
                  </span>
                )}
              </Link>
              {!isAdmin && (
                <Link
                  to="/messages"
                  className="position-relative d-inline-flex align-items-center justify-content-center p-1 text-decoration-none"
                  style={{ color: 'var(--av-dark)' }}
                  aria-label={`Messages (${unreadMessages} unread)`}
                  title="Messages"
                >
                  <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                    <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
                  </svg>
                  {unreadMessages > 0 && (
                    <span
                      className="position-absolute top-0 start-100 translate-middle badge rounded-pill"
                      style={{ backgroundColor: 'var(--av-aubergine)', color: '#fff', fontSize: '0.68rem' }}
                    >
                      {unreadMessages > 99 ? '99+' : unreadMessages}
                    </span>
                  )}
                </Link>
              )}
              <div className="d-flex align-items-center gap-2">
                <span className="av-avatar" style={{ width: 32, height: 32, fontSize: '0.78rem' }}>
                  {getInitials(user?.displayName || user?.email)}
                </span>
                <button
                  type="button"
                  onClick={handleLogout}
                  className="av-btn av-btn-outline av-btn-press py-1 px-3"
                  style={{ fontSize: '0.84rem' }}
                >
                  Log out
                </button>
              </div>
            </>
          ) : (
            <>
              <Link to="/login" className="fw-medium text-decoration-none" style={{ fontSize: '0.92rem' }}>
                Log in
              </Link>
              <Link to="/register" className="av-btn av-btn-aubergine av-btn-press py-2 px-4" style={{ fontSize: '0.88rem' }}>
                Sign up
              </Link>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
