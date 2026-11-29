import { Link } from 'react-router-dom';

export default function Footer() {
  return (
    <footer className="av-footer mt-auto">
      <div className="container d-flex flex-column flex-md-row align-items-start align-items-md-center justify-content-between gap-2">
        <div>
          Availync &middot; Pakistan &middot; Local service professionals across Pakistan
        </div>
        <div className="d-flex gap-3">
          <Link to="/explore" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Explore services
          </Link>
          <Link to="/provider/onboarding" className="text-decoration-none" style={{ color: 'rgba(255,255,255,0.8)' }}>
            Become a provider
          </Link>
        </div>
      </div>
    </footer>
  );
}
