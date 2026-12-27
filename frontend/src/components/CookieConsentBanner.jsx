import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useCookieConsent } from '../context/CookieConsentContext.jsx';

export default function CookieConsentBanner() {
  const { consent, modalOpen, saveConsent, acceptAll, rejectOptional, openPreferences, closePreferences } =
    useCookieConsent();
  const [analytics, setAnalytics] = useState(consent.analytics);
  const [marketing, setMarketing] = useState(consent.marketing);

  if (consent.decided && !modalOpen) {
    return null;
  }

  return (
    <div
      role="dialog"
      aria-label="Cookie preferences"
      className="position-fixed bottom-0 start-0 end-0 p-3"
      style={{ zIndex: 1080, pointerEvents: 'none' }}
    >
      <div className="container" style={{ maxWidth: 920 }}>
        <div
          className="av-card p-3 p-md-4 shadow-lg"
          style={{ borderColor: 'var(--av-border-strong)', pointerEvents: 'auto' }}
        >
          <div className="d-flex flex-column flex-md-row align-items-md-center justify-content-between gap-3">
            <div>
              <strong className="d-block mb-1">Cookie preferences</strong>
              <p className="small text-muted mb-0">
                Essential security cookies keep login sessions and CSRF protection active regardless of optional settings. Optional analytics and marketing scripts are not active in this deployment and stay disabled unless explicitly enabled.{' '}
                <Link to="/legal/cookies" className="fw-semibold">
                  Cookie Policy
                </Link>
              </p>
            </div>
            <div className="d-flex flex-wrap gap-2 flex-shrink-0">
              <button type="button" onClick={rejectOptional} className="av-btn av-btn-outline btn-sm">
                Reject optional
              </button>
              <button
                type="button"
                onClick={() => {
                  setAnalytics(consent.analytics);
                  setMarketing(consent.marketing);
                  if (modalOpen) closePreferences();
                  else openPreferences();
                }}
                className="av-btn av-btn-outline btn-sm"
              >
                Customize
              </button>
              <button type="button" onClick={acceptAll} className="av-btn av-btn-aubergine btn-sm">
                Accept all
              </button>
            </div>
          </div>

          {modalOpen && (
            <div className="mt-3 pt-3 border-top">
              <div className="form-check mb-2">
                <input className="form-check-input" type="checkbox" checked disabled id="ck-essential" />
                <label className="form-check-label small" htmlFor="ck-essential">
                  <strong>Essential &amp; Security Cookies</strong> (always active for login &amp; CSRF protection)
                </label>
              </div>
              <div className="form-check mb-2">
                <input
                  className="form-check-input"
                  type="checkbox"
                  id="ck-analytics"
                  checked={analytics}
                  onChange={(e) => setAnalytics(e.target.checked)}
                />
                <label className="form-check-label small" htmlFor="ck-analytics">
                  <strong>Optional Analytics</strong> (not currently enabled; would help measure search quality if configured)
                </label>
              </div>
              <div className="form-check mb-3">
                <input
                  className="form-check-input"
                  type="checkbox"
                  id="ck-marketing"
                  checked={marketing}
                  onChange={(e) => setMarketing(e.target.checked)}
                />
                <label className="form-check-label small" htmlFor="ck-marketing">
                  <strong>Optional Marketing</strong> (not currently enabled; no promotional trackers are loaded)
                </label>
              </div>
              <button
                type="button"
                className="av-btn av-btn-aubergine btn-sm"
                onClick={() => saveConsent({ analytics, marketing })}
              >
                Save preferences
              </button>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
