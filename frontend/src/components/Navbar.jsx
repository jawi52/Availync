import { useState } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import BrandLogo from './BrandLogo.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { getInitials } from '../utils/formatters.js';

export default function Navbar() {
  const { user, isAuthenticated, isAdmin, hasProviderProfile, activeMode, logout } = useAuth();
  const { unreadNotifications, unreadMessages } = useRealtime();
  const navigate = useNavigate();
  const location = useLocation();
  const [openPath, setOpenPath] = useState(null);
  const menuOpen = openPath === location.pathname;

  const handleLogout = async () => {
    setOpenPath(null);
    await logout();
    navigate('/');
  };

  const dashboardHref = isAdmin
    ? '/admin'
    : hasProviderProfile && activeMode === 'provider'
      ? '/provider/dashboard'
      : '/customer/dashboard';
  const notificationsHref = isAdmin
    ? '/notifications'
    : hasProviderProfile && activeMode === 'provider'
      ? '/provider/notifications'
      : '/customer/notifications';
  const messagesHref =
    hasProviderProfile && activeMode === 'provider'
      ? '/provider/messages'
      : '/customer/messages';
  const navClass = ({ isActive }) => `av-nav-link${isActive ? ' active' : ''}`;

  const primaryLinks = (
    <>
      <NavLink to="/" end className={navClass}>
        Home
      </NavLink>
      <NavLink to="/explore" className={navClass}>
        Explore
      </NavLink>
      <NavLink to="/team-builder" className={navClass}>
        Build a team
      </NavLink>
      <NavLink to="/provider/onboarding" className={navClass}>
        Join as a pro
      </NavLink>
    </>
  );

  return (
    <header className="av-navbar">
      <div className="container d-flex align-items-center justify-content-between gap-3">
        <Link to="/" className="text-decoration-none d-inline-flex align-items-center">
          <BrandLogo />
        </Link>

        {/* Desktop navigation */}
        <nav className="d-none d-lg-flex align-items-center gap-2" aria-label="Primary navigation">
          {primaryLinks}

          <span
            className="mx-1"
            style={{ width: 1, height: 20, backgroundColor: 'var(--av-border)' }}
            aria-hidden="true"
          />

          {isAuthenticated ? (
            <div className="d-flex align-items-center gap-2">
              <NavLink to={dashboardHref} className={navClass}>
                Dashboard
              </NavLink>
              <Link
                to={notificationsHref}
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
                  to={messagesHref}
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
              <span className="av-avatar ms-1" style={{ width: 32, height: 32, fontSize: '0.78rem' }}>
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
          ) : (
            <div className="d-flex align-items-center gap-2">
              <NavLink to="/login" className={navClass}>
                Log in
              </NavLink>
              <Link to="/register" className="av-btn av-btn-aubergine av-btn-press py-2 px-4" style={{ fontSize: '0.88rem' }}>
                Sign up
              </Link>
            </div>
          )}
        </nav>

        {/* Mobile controls */}
        <div className="d-flex d-lg-none align-items-center gap-2">
          {isAuthenticated && (
            <Link
              to={notificationsHref}
              className="position-relative d-inline-flex align-items-center justify-content-center p-2 text-decoration-none"
              style={{ color: 'var(--av-dark)' }}
              aria-label={`Notifications (${unreadNotifications} unread)`}
            >
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                <path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9" />
                <path d="M13.73 21a2 2 0 0 1-3.46 0" />
              </svg>
              {unreadNotifications > 0 && (
                <span
                  className="position-absolute top-0 start-100 translate-middle badge rounded-pill"
                  style={{ backgroundColor: 'var(--av-coral)', color: '#fff', fontSize: '0.65rem' }}
                >
                  {unreadNotifications > 99 ? '99+' : unreadNotifications}
                </span>
              )}
            </Link>
          )}
          <button
            type="button"
            className="av-nav-toggle"
            aria-expanded={menuOpen}
            aria-label="Toggle navigation"
            onClick={() => setOpenPath((prev) => (prev === location.pathname ? null : location.pathname))}
          >
            {menuOpen ? (
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" aria-hidden="true">
                <line x1="18" y1="6" x2="6" y2="18" />
                <line x1="6" y1="6" x2="18" y2="18" />
              </svg>
            ) : (
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" aria-hidden="true">
                <line x1="3" y1="6" x2="21" y2="6" />
                <line x1="3" y1="12" x2="21" y2="12" />
                <line x1="3" y1="18" x2="21" y2="18" />
              </svg>
            )}
          </button>
        </div>
      </div>

      {/* Mobile collapsible menu */}
      {menuOpen && (
        <div className="d-lg-none av-mobile-menu">
          <nav className="container d-flex flex-column gap-1" aria-label="Mobile navigation">
            {primaryLinks}
            <hr className="my-2" style={{ borderColor: 'var(--av-border)' }} />
            {isAuthenticated ? (
              <>
                <NavLink to={dashboardHref} className={navClass}>
                  Dashboard
                </NavLink>
                {!isAdmin && (
                  <NavLink to={messagesHref} className={navClass}>
                    Messages {unreadMessages > 0 ? `(${unreadMessages})` : ''}
                  </NavLink>
                )}
                <div className="d-flex align-items-center justify-content-between pt-2">
                  <div className="d-flex align-items-center gap-2">
                    <span className="av-avatar" style={{ width: 32, height: 32, fontSize: '0.78rem' }}>
                      {getInitials(user?.displayName || user?.email)}
                    </span>
                    <span className="small fw-semibold">{user?.displayName || user?.email}</span>
                  </div>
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
              <div className="d-flex gap-2 pt-1">
                <Link to="/login" className="av-btn av-btn-outline av-btn-press flex-fill">
                  Log in
                </Link>
                <Link to="/register" className="av-btn av-btn-aubergine av-btn-press flex-fill">
                  Sign up
                </Link>
              </div>
            )}
          </nav>
        </div>
      )}
    </header>
  );
}
