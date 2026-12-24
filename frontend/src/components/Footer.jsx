import { Link } from 'react-router-dom';
import BrandLogo from './BrandLogo.jsx';
import { useCookieConsent } from '../context/CookieConsentContext.jsx';

export default function Footer() {
  const { openPreferences } = useCookieConsent();

  return (
    <footer className="av-footer mt-auto">
      <div className="container">
        <div className="row g-4 pb-4">
          <div className="col-12 col-md-5 col-lg-4">
            <Link to="/" className="text-decoration-none d-inline-block mb-3">
              <BrandLogo inverted height={34} />
            </Link>
            <p className="small mb-0" style={{ color: 'rgba(255,255,255,0.7)', maxWidth: 300 }}>
              Transparent local service discovery, real-time availability, and fair booking across Pakistan.
            </p>
          </div>

          <div className="col-6 col-md-3 col-lg-3">
            <div className="av-footer-heading">Marketplace</div>
            <ul className="list-unstyled d-flex flex-column gap-2 mb-0">
              <li><Link to="/" className="av-footer-link">Home</Link></li>
              <li><Link to="/explore" className="av-footer-link">Explore services</Link></li>
              <li><Link to="/team-builder" className="av-footer-link">Build a team</Link></li>
              <li><Link to="/request/new" className="av-footer-link">Post a request</Link></li>
            </ul>
          </div>

          <div className="col-6 col-md-4 col-lg-2">
            <div className="av-footer-heading">Providers</div>
            <ul className="list-unstyled d-flex flex-column gap-2 mb-0">
              <li><Link to="/provider/onboarding" className="av-footer-link">Become a provider</Link></li>
              <li><Link to="/login" className="av-footer-link">Log in</Link></li>
              <li><Link to="/register" className="av-footer-link">Sign up</Link></li>
              <li><Link to="/admin/login" className="av-footer-link">Admin Portal</Link></li>
            </ul>
          </div>

          <div className="col-12 col-md-12 col-lg-3">
            <div className="av-footer-heading">Legal &amp; Privacy</div>
            <ul className="list-unstyled d-flex flex-column gap-2 mb-0">
              <li><Link to="/legal/terms" className="av-footer-link">Terms of Service</Link></li>
              <li><Link to="/legal/privacy" className="av-footer-link">Privacy Policy</Link></li>
              <li><Link to="/legal/gps-location" className="av-footer-link">Location Notice</Link></li>
              <li>
                <button
                  type="button"
                  onClick={openPreferences}
                  className="btn btn-link p-0 av-footer-link text-start"
                >
                  Cookie preferences
                </button>
              </li>
            </ul>
          </div>
        </div>

        <div
          className="pt-3 d-flex flex-column flex-sm-row align-items-start align-items-sm-center justify-content-between gap-2 small"
          style={{ borderTop: '1px solid rgba(255,255,255,0.12)', color: 'rgba(255,255,255,0.62)' }}
        >
          <span>&copy; {new Date().getFullYear()} Availync &middot; Pakistan</span>
          <span>Local service professionals across Pakistan</span>
        </div>
      </div>
    </footer>
  );
}
