import { Link } from 'react-router-dom';
import { useCookieConsent } from '../context/CookieConsentContext.jsx';

export default function Footer() {
  const { openPreferences } = useCookieConsent();

  return (
    <footer className="av-footer mt-auto">
      <div className="container d-flex flex-column flex-md-row align-items-start align-items-md-center justify-content-between gap-2">
        <div>
          Availync &middot; Pakistan &middot; Local service professionals across Pakistan
        </div>
        <div className="d-flex flex-wrap gap-3 align-items-center">
          <Link to="/explore" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Explore services
          </Link>
          <Link to="/provider/onboarding" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Become a provider
          </Link>
          <Link to="/legal/terms" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Terms
          </Link>
          <Link to="/legal/privacy" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Privacy
          </Link>
          <Link to="/legal/gps-location" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Location Notice
          </Link>
          <button
            type="button"
            onClick={openPreferences}
            className="btn btn-link p-0 text-decoration-none"
            style={{ color: 'rgba(255,255,255,0.8)', fontSize: 'inherit' }}
          >
            Cookie preferences
          </button>
        </div>
      </div>
    </footer>
  );
}
