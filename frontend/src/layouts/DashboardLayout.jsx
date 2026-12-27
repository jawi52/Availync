import { useEffect, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import BrandLogo from '../components/BrandLogo.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { getInitials } from '../utils/formatters.js';

function SidebarIcon({ name }) {
  const common = {
    width: 17,
    height: 17,
    viewBox: '0 0 24 24',
    fill: 'none',
    stroke: 'currentColor',
    strokeWidth: '1.9',
    strokeLinecap: 'round',
    strokeLinejoin: 'round',
    'aria-hidden': true,
    className: 'flex-shrink-0',
  };
  switch (name) {
    case 'dashboard':
      return (
        <svg {...common}>
          <rect x="3" y="3" width="7" height="7" rx="1.5" />
          <rect x="14" y="3" width="7" height="7" rx="1.5" />
          <rect x="14" y="14" width="7" height="7" rx="1.5" />
          <rect x="3" y="14" width="7" height="7" rx="1.5" />
        </svg>
      );
    case 'requests':
      return (
        <svg {...common}>
          <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
          <polyline points="14 2 14 8 20 8" />
          <line x1="16" y1="13" x2="8" y2="13" />
          <line x1="16" y1="17" x2="8" y2="17" />
        </svg>
      );
    case 'jobs':
      return (
        <svg {...common}>
          <rect x="2" y="7" width="20" height="14" rx="2" ry="2" />
          <path d="M16 21V5a2 2 0 0 0-2-2h-4a2 2 0 0 0-2 2v16" />
        </svg>
      );
    case 'messages':
      return (
        <svg {...common}>
          <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
        </svg>
      );
    case 'notifications':
      return (
        <svg {...common}>
          <path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9" />
          <path d="M13.73 21a2 2 0 0 1-3.46 0" />
        </svg>
      );
    case 'search':
      return (
        <svg {...common}>
          <circle cx="11" cy="11" r="8" />
          <line x1="21" y1="21" x2="16.65" y2="16.65" />
        </svg>
      );
    case 'pro':
      return (
        <svg {...common}>
          <path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2" />
          <circle cx="8.5" cy="7" r="4" />
          <line x1="20" y1="8" x2="20" y2="14" />
          <line x1="23" y1="11" x2="17" y2="11" />
        </svg>
      );
    case 'calendar':
      return (
        <svg {...common}>
          <rect x="3" y="4" width="18" height="18" rx="2" ry="2" />
          <line x1="16" y1="2" x2="16" y2="6" />
          <line x1="8" y1="2" x2="8" y2="6" />
          <line x1="3" y1="10" x2="21" y2="10" />
        </svg>
      );
    case 'listings':
      return (
        <svg {...common}>
          <line x1="8" y1="6" x2="21" y2="6" />
          <line x1="8" y1="12" x2="21" y2="12" />
          <line x1="8" y1="18" x2="21" y2="18" />
          <line x1="3" y1="6" x2="3.01" y2="6" />
          <line x1="3" y1="12" x2="3.01" y2="12" />
          <line x1="3" y1="18" x2="3.01" y2="18" />
        </svg>
      );
    case 'portfolio':
      return (
        <svg {...common}>
          <rect x="3" y="3" width="18" height="18" rx="2" ry="2" />
          <circle cx="8.5" cy="8.5" r="1.5" />
          <polyline points="21 15 16 10 5 21" />
        </svg>
      );
    case 'logout':
      return (
        <svg {...common}>
          <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4" />
          <polyline points="16 17 21 12 16 7" />
          <line x1="21" y1="12" x2="9" y2="12" />
        </svg>
      );
    default:
      return (
        <svg {...common}>
          <circle cx="12" cy="12" r="9" />
        </svg>
      );
  }
}

export default function DashboardLayout({ mode = 'customer', children }) {
  const { user, isAdmin, hasProviderProfile, activeMode, setActiveMode, logout } = useAuth();
  const { unreadNotifications, unreadMessages } = useRealtime();
  const location = useLocation();
  const navigate = useNavigate();
  const [quickQuery, setQuickQuery] = useState('');
  const [openPath, setOpenPath] = useState(null);
  const menuOpen = openPath === location.pathname;

  const isAdminLayout = mode === 'admin';
  const notificationsHref = isAdminLayout
    ? '/notifications'
    : mode === 'provider'
      ? '/provider/notifications'
      : '/customer/notifications';
  const messagesHref = mode === 'provider' ? '/provider/messages' : '/customer/messages';

  // Keep activeMode synchronized with explicit customer/provider layout routes
  // so navigating directly to /provider/messages or refreshing preserves context.
  useEffect(() => {
    if (isAdminLayout) return;
    if (mode === 'provider' && hasProviderProfile && activeMode !== 'provider') {
      setActiveMode('provider');
    } else if (mode === 'customer' && location.pathname.startsWith('/customer/') && activeMode !== 'customer') {
      setActiveMode('customer');
    }
  }, [isAdminLayout, mode, hasProviderProfile, activeMode, setActiveMode, location.pathname]);

  const customerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/customer/dashboard', icon: 'dashboard' },
    { group: 'MENU', label: 'My requests', to: '/customer/requests', icon: 'requests' },
    { group: 'MENU', label: 'Jobs', to: '/customer/jobs', icon: 'jobs' },
    { group: 'MENU', label: 'Messages', to: '/customer/messages', icon: 'messages', badge: unreadMessages },
    { group: 'MENU', label: 'Notifications', to: '/customer/notifications', icon: 'notifications', badge: unreadNotifications },
    { group: 'GENERAL', label: 'Find a provider', to: '/search', icon: 'search' },
    { group: 'GENERAL', label: 'Join as a pro', to: '/provider/onboarding', icon: 'pro' },
    { group: 'GENERAL', label: 'Account & security', to: '/account/security', icon: 'pro' },
  ];

  const providerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/provider/dashboard', icon: 'dashboard' },
    { group: 'MENU', label: 'Requests', to: '/provider/requests', icon: 'requests' },
    { group: 'MENU', label: 'Jobs', to: '/provider/jobs', icon: 'jobs' },
    { group: 'MENU', label: 'Messages', to: '/provider/messages', icon: 'messages', badge: unreadMessages },
    { group: 'MENU', label: 'Notifications', to: '/provider/notifications', icon: 'notifications', badge: unreadNotifications },
    { group: 'MENU', label: 'Availability', to: '/provider/availability', icon: 'calendar' },
    { group: 'MENU', label: 'Listings', to: '/provider/listings', icon: 'listings' },
    { group: 'MENU', label: 'Portfolio', to: '/provider/portfolio', icon: 'portfolio' },
    { group: 'GENERAL', label: 'Edit profile', to: '/provider/onboarding', icon: 'pro' },
    { group: 'GENERAL', label: 'Account & security', to: '/account/security', icon: 'pro' },
    ...(user?.id ? [{ group: 'GENERAL', label: 'Public profile', to: `/providers/${user.id}`, icon: 'search' }] : []),
  ];

  const adminMenu = [
    { group: 'MANAGE', label: 'Dashboard', to: '/admin', icon: 'dashboard' },
    { group: 'MANAGE', label: 'Announcements', to: '/admin/announcements', icon: 'requests' },
    { group: 'MANAGE', label: 'Notifications', to: '/notifications', icon: 'notifications', badge: unreadNotifications },
    { group: 'MANAGE', label: 'Users', to: '/admin/users', icon: 'pro' },
    { group: 'MANAGE', label: 'Reviews', to: '/admin/reviews', icon: 'jobs' },
    { group: 'MANAGE', label: 'AI & Limits', to: '/admin/ai', icon: 'search' },
    { group: 'MANAGE', label: 'Account & security', to: '/account/security', icon: 'pro' },
  ];

  const items = isAdminLayout ? adminMenu : mode === 'provider' ? providerMenu : customerMenu;
  const groups = [...new Set(items.map((i) => i.group))];

  const handleSearchSubmit = (e) => {
    e.preventDefault();
    if (!quickQuery.trim()) return;
    navigate(`/search?q=${encodeURIComponent(quickQuery.trim())}`);
  };

  const handleLogout = async () => {
    setOpenPath(null);
    await logout();
    navigate('/');
  };

  return (
    <div className="av-dash-shell">
      <aside className={`av-dash-sidebar ${isAdminLayout ? 'is-admin' : ''}`}>
        <div className="av-dash-sidebar-head d-flex align-items-center justify-content-between gap-2">
          <Link
            to="/"
            className="text-decoration-none"
          >
            <BrandLogo suffix={isAdminLayout ? 'Admin' : ''} inverted />
          </Link>

          <button
            type="button"
            className="av-dash-toggle d-lg-none"
            aria-label={menuOpen ? 'Close dashboard menu' : 'Open dashboard menu'}
            aria-expanded={menuOpen}
            onClick={() => setOpenPath(menuOpen ? null : location.pathname)}
          >
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" aria-hidden="true">
              {menuOpen ? (
                <>
                  <line x1="6" y1="6" x2="18" y2="18" />
                  <line x1="18" y1="6" x2="6" y2="18" />
                </>
              ) : (
                <>
                  <line x1="3" y1="6" x2="21" y2="6" />
                  <line x1="3" y1="12" x2="21" y2="12" />
                  <line x1="3" y1="18" x2="21" y2="18" />
                </>
              )}
            </svg>
          </button>
        </div>

        <div className={`av-dash-sidebar-body ${menuOpen ? 'is-open' : ''} d-lg-flex flex-column flex-grow-1`}>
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
                        onClick={() => setOpenPath(null)}
                        className={`av-sidebar-item av-btn-press justify-content-between ${active ? 'active' : ''}`}
                      >
                        <span className="d-inline-flex align-items-center gap-2 min-w-0">
                          <SidebarIcon name={item.icon} />
                          <span className="text-truncate">{item.label}</span>
                        </span>
                        {item.badge > 0 && (
                          <span
                            className="rounded-pill px-2 fw-bold"
                            style={{
                              fontSize: '0.7rem',
                              lineHeight: 1.5,
                              backgroundColor: active ? 'var(--av-coral)' : 'rgba(91, 187, 123, 0.22)',
                              color: active ? '#0D261F' : '#ffffff',
                            }}
                          >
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
              <SidebarIcon name="logout" />
              <span>Log out</span>
            </button>
          </nav>

          {!isAdminLayout && (
            <div className="av-card-wavy p-3 mt-3">
              <div className="fw-bold small text-white mb-1" style={{ lineHeight: 1.3 }}>
                {mode === 'provider' ? 'Grow your bookings' : 'Need a local pro?'}
              </div>
              <p className="mb-3" style={{ fontSize: '0.73rem', color: 'rgba(255,255,255,0.75)', lineHeight: 1.4 }}>
                {mode === 'provider'
                  ? 'Keep your availability and listings updated.'
                  : 'Get matched with verified pros in minutes.'}
              </p>
              <Link
                to={mode === 'provider' ? '/provider/listings' : '/request/new'}
                className="av-btn av-btn-coral av-btn-press btn-sm w-100 justify-content-center"
                style={{ fontSize: '0.78rem', padding: '0.4rem 0.75rem' }}
              >
                {mode === 'provider' ? 'Manage listings' : 'New request'}
              </Link>
            </div>
          )}
        </div>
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

          <div className="d-flex align-items-center gap-2 gap-sm-3 flex-wrap av-dash-header-actions">
            {!isAdminLayout && (
              <div className="av-role-switch" role="group" aria-label="Workspace mode">
                <button
                  type="button"
                  className={mode === 'customer' ? 'active' : ''}
                  onClick={() => {
                    setActiveMode('customer');
                    navigate('/customer/dashboard');
                  }}
                >
                  Customer
                </button>
                <button
                  type="button"
                  className={mode === 'provider' ? 'active' : ''}
                  onClick={() => {
                    if (hasProviderProfile) {
                      setActiveMode('provider');
                      navigate('/provider/dashboard');
                    } else {
                      navigate('/provider/onboarding');
                    }
                  }}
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

            {!isAdminLayout && (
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

// Renders the role-aware dashboard sidebar, header badges, mode switcher, and account navigation.
