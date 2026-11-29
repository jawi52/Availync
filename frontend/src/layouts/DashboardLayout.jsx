import { useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext.jsx';
import { getInitials } from '../utils/formatters.js';

export default function DashboardLayout({ mode = 'customer', children }) {
  const { user, isAdmin, hasProviderProfile, logout } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const [quickQuery, setQuickQuery] = useState('');

  const isAdminLayout = mode === 'admin';

  const customerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/customer/dashboard' },
    { group: 'MENU', label: 'My requests', to: '/customer/requests' },
    { group: 'MENU', label: 'Jobs', to: '/customer/jobs' },
    { group: 'GENERAL', label: 'Find a provider', to: '/search' },
    { group: 'GENERAL', label: 'Join as a pro', to: '/provider/onboarding' },
  ];

  const providerMenu = [
    { group: 'MENU', label: 'Dashboard', to: '/provider/dashboard' },
    { group: 'MENU', label: 'Requests', to: '/provider/requests' },
    { group: 'MENU', label: 'Jobs', to: '/provider/jobs' },
    { group: 'MENU', label: 'Availability', to: '/provider/availability' },
    { group: 'MENU', label: 'Listings', to: '/provider/listings' },
    { group: 'MENU', label: 'Portfolio', to: '/provider/portfolio' },
    { group: 'GENERAL', label: 'Edit profile', to: '/provider/onboarding' },
    ...(user?.id ? [{ group: 'GENERAL', label: 'Public profile', to: `/providers/${user.id}` }] : []),
  ];

  const adminMenu = [
    { group: 'MANAGE', label: 'Dashboard', to: '/admin' },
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
                      className={`av-sidebar-item av-btn-press ${active ? 'active' : ''}`}
                    >
                      {item.label}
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
