import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext.jsx';
import { getInitials } from '../utils/formatters.js';

export default function Navbar() {
  const { user, isAuthenticated, isAdmin, hasProviderProfile, logout } = useAuth();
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
