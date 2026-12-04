import { useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { getInitials } from '../utils/formatters.js';

export default function DashboardLayout({ mode = 'customer', children }) {
  const { user, isAdmin, hasProviderProfile, logout } = useAuth();
  const { unreadNotifications, unreadMessages } = useRealtime();
  const location = useLocation();
  const navigate = useNavigate();
  const [quickQuery, setQuickQuery] = useState('');

  const isAdminLayout = mode === 'admin';

  const customerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/customer/dashboard' },
    { group: 'MENU', label: 'My requests', to: '/customer/requests' },
    { group: 'MENU', label: 'Jobs', to: '/customer/jobs' },
    { group: 'MENU', label: 'Messages', to: '/messages', badge: unreadMessages },
    { group: 'MENU', label: 'Notifications', to: '/notifications', badge: unreadNotifications },
    { group: 'GENERAL', label: 'Find a provider', to: '/search' },
    { group: 'GENERAL', label: 'Join as a pro', to: '/provider/onboarding' },
  ];

  const providerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/provider/dashboard' },
    { group: 'MENU', label: 'Requests', to: '/provider/requests' },
    { group: 'MENU', label: 'Jobs', to: '/provider/jobs' },
    { group: 'MENU', label: 'Messages', to: '/messages', badge: unreadMessages },
    { group: 'MENU', label: 'Notifications', to: '/notifications', badge: unreadNotifications },
    { group: 'MENU', label: 'Availability', to: '/provider/availability' },
    { group: 'MENU', label: 'Listings', to: '/provider/listings' },
    { group: 'MENU', label: 'Portfolio', to: '/provider/portfolio' },
    { group: 'GENERAL', label: 'Edit profile', to: '/provider/onboarding' },
    ...(user?.id ? [{ group: 'GENERAL', label: 'Public profile', to: `/providers/${user.id}` }] : []),
  ];

  const adminMenu = [
    { group: 'MANAGE', label: 'Dashboard', to: '/admin' },
    { group: 'MANAGE', label: 'Announcements', to: '/admin/announcements' },
    { group: 'MANAGE', label: 'Notifications', to: '/notifications', badge: unreadNotifications },
    { group: 'MANAGE', label: 'Users', to: '/admin/users' },
    { group: 'MANAGE', label: 'Reviews', to: '/admin/reviews' },
  ];

  const items = isAdminLayout ? adminMenu : mode === 'provider' ? providerMenu : customerMenu;
  const groups = [...new Set(items.map((i) => i.group))];

  const handleSearchSubmit = (e) => {
    e.preventDefault();
    if (!quickQuery.trim()) return;
    navigate(`/search?q=${encodeURIComponent(quickQuery.trim())}`);
  };

  const handleLogout = async () => {
    await logout();
    navigate('/');
  };

  return (
    <div className="av-dash-shell">
      <aside className={`av-dash-sidebar ${isAdminLayout ? 'is-admin' : ''}`}>
        <div className="px-2 mb-3">
          <Link
            to="/"
            className="av-brand-wordmark"
            style={isAdminLayout ? { color: '#ffffff' } : undefined}
          >
            {isAdminLayout ? 'Availync Admin' : 'Availync'}
          </Link>
        </div>

        <nav className="flex-grow-1" aria-label="Dashboard navigation">
          {groups.map((group) => (
            <div key={group} className="mb-2">
              <div className="av-sidebar-label">{group}</div>
              {items
                .filter((i) => i.group === group)
                .map((item) => {
                  const active = location.pathname === item.to;
                  return (
                    <Link
                      key={item.to}
                      to={item.to}
                      className={`av-sidebar-item av-btn-press d-flex align-items-center justify-content-between ${active ? 'active' : ''}`}
                    >
                      <span>{item.label}</span>
                      {item.badge > 0 && (
                        <span className="av-badge av-badge-coral" style={{ fontSize: '0.7rem' }}>
                          {item.badge > 99 ? '99+' : item.badge}
                        </span>
                      )}
                    </Link>
                  );
                })}
            </div>
          ))}

          <div className="av-sidebar-label">ACCOUNT</div>
          <button type="button" onClick={handleLogout} className="av-sidebar-item av-btn-press">
            Log out
          </button>
        </nav>
      </aside>

      <div className="av-dash-main">
        <header className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
          <form onSubmit={handleSearchSubmit} className="flex-grow-1" style={{ maxWidth: 360 }}>
            <input
              type="search"
              className="av-input av-input-pill"
              placeholder="Search services across Pakistan..."
              value={quickQuery}
              onChange={(e) => setQuickQuery(e.target.value)}
              aria-label="Search services"
            />
          </form>

          <div className="d-flex align-items-center gap-3 flex-wrap">
            {!isAdminLayout && (
              <div className="av-role-switch" role="group" aria-label="Workspace mode">
                <button
                  type="button"
                  className={mode === 'customer' ? 'active' : ''}
                  onClick={() => navigate('/customer/dashboard')}
                >
                  Customer
                </button>
                <button
                  type="button"
                  className={mode === 'provider' ? 'active' : ''}
                  onClick={() =>
                    navigate(hasProviderProfile ? '/provider/dashboard' : '/provider/onboarding')
                  }
                >
                  Provider
                </button>
              </div>
            )}

            {isAdmin && !isAdminLayout && (
              <Link to="/admin" className="av-btn av-btn-dark py-1 px-3" style={{ fontSize: '0.82rem' }}>
                Admin
              </Link>
            )}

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

            {!isAdminLayout && (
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
              <span className="fw-semibold small d-none d-sm-inline">
                {user?.displayName || user?.email || 'Account'}
              </span>
              <span className="av-avatar" style={{ width: 36, height: 36, fontSize: '0.84rem' }}>
                {getInitials(user?.displayName || user?.email)}
              </span>
            </div>
          </div>
        </header>

        <div className="av-page-enter">{children}</div>
      </div>
    </div>
  );
}
