import { Link, useNavigate, useParams } from 'react-router-dom';
import { useCookieConsent } from '../context/CookieConsentContext.jsx';

const POLICIES = [
  {
    slug: 'terms',
    title: 'Terms and Conditions',
    sections: [
      {
        heading: '1. Platform Role',
        body: 'Availync is a service-provider discovery, negotiation, booking, and coordination platform operating initially in Pakistan. Availync connects customers with independent service providers and facilitates request matching, offers, and job scheduling. Service providers are independent contractors, not employees of Availync.',
      },
      {
        heading: '2. User, Customer & Provider Responsibilities',
        body: 'All users must provide accurate account information, maintain account security, and comply with applicable laws of Pakistan. Providers are solely responsible for the accuracy of their listings, claimed experience, pricing, licensing, and the quality and safety of work performed. Customers are responsible for providing accurate service descriptions, safe property access, and timely communication.',
      },
      {
        heading: '3. Quotes, Negotiation, Bookings & Cancellations',
        body: 'Prices and appointment windows are negotiated through Availync’s Offer and Counteroffer workflow. An offer becomes an active job only when explicitly accepted by the counterparty. Cancellations must be recorded through the platform with a valid reason.',
      },
      {
        heading: '4. Property Access, Damage, Liability & Governing Law',
        body: 'Customers and providers must exercise reasonable care regarding property access and safety. To the extent permitted by applicable law in Pakistan, Availync limits liability for indirect or consequential losses arising from third-party service performance, without excluding any liability or statutory consumer rights that cannot lawfully be waived.',
      },
    ],
  },
  {
    slug: 'privacy',
    title: 'Privacy Policy',
    sections: [
      {
        heading: 'Information We Collect & Why',
        body: 'We collect account identity details (name, email, Google OAuth verification status), provider profile details (bio, service categories, availability rules, base coordinates), service request descriptions, confirmed service destinations, offers, jobs, and reviews. Data is stored in SQL Server to operate discovery, booking, and safety moderation.',
      },
      {
        heading: 'External AI Processing (Google Gemini & Groq Cloud)',
        body: 'When you use natural-language service search or the Availync AI support assistant, your search query or assistant message (together with general platform category guidance, never your passwords, OAuth secrets, or private customer–provider direct messages) is sent from the Availync backend to Google Gemini (primary) or Groq Cloud (automatic fallback) solely to interpret your request or answer Availync workflow questions.',
      },
      {
        heading: 'Retention, Account Rights & Privacy Contact',
        body: 'Job status history and accepted-job destination snapshots are retained for operational integrity. Private customer–provider chat message text is permanently deleted when a job reaches Completed status. You may request review, export, correction, or deletion of your account information by contacting privacy@availync.pk.',
      },
    ],
  },
  {
    slug: 'cookies',
    title: 'Cookie Policy',
    sections: [
      {
        heading: 'Essential Authentication & Security Cookies',
        body: 'Availync uses strictly necessary HttpOnly cookies (availync.auth for authenticated sessions and availync.csrf for anti-forgery CSRF protection). These cookies are required for core account login and form security and remain active even if optional cookie categories are rejected.',
      },
      {
        heading: 'Consent Storage & Optional Analytics / Marketing Status',
        body: 'Your cookie preference choice (version 2026-12) is saved locally in browser localStorage (availync_cookie_consent_v1). Optional Analytics and Optional Marketing tracking integrations are NOT currently enabled or loaded in this version of Availync; rejecting or withdrawing consent clears any optional client storage keys.',
      },
    ],
  },
  {
    slug: 'gps-location',
    title: 'GPS & Location Privacy Notice',
    sections: [
      {
        heading: 'Service Destination vs. Current GPS',
        body: 'Your confirmed service destination may differ from your current GPS location. Availync never silently overwrites your service destination with background GPS. Browser GPS permission is requested only when you explicitly click "Use GPS" or when an assigned provider initiates "Start Directions".',
      },
      {
        heading: 'Who Can Access Job Destinations',
        body: 'Exact accepted-job destination coordinates and addresses are saved as an immutable snapshot upon offer acceptance and are accessible only to the assigned provider for that job—never to unrelated providers.',
      },
    ],
  },
  {
    slug: 'customer-terms',
    title: 'Customer Terms',
    sections: [
      {
        heading: 'Requesting Services',
        body: 'Customers must accurately specify their service category, destination, and preferred window, and conduct price negotiation through the official offer controls.',
      },
    ],
  },
  {
    slug: 'provider-terms',
    title: 'Provider Terms',
    sections: [
      {
        heading: 'Listings, Availability & Fulfillment',
        body: 'Providers must keep their service listings, radius, and weekly availability accurate, honour accepted job terms, and use customer destination details strictly for fulfilling the accepted appointment.',
      },
    ],
  },
  {
    slug: 'messaging-policy',
    title: 'Messaging & Communication Policy',
    sections: [
      {
        heading: 'Purpose & Automatic Clearing',
        body: 'In-app messaging is for arrival, access, and service coordination. Private message text is not shared with administrators unless a participant submits a formal report, and all message content is permanently deleted when the associated job is marked Completed.',
      },
    ],
  },
  {
    slug: 'acceptable-use',
    title: 'Acceptable Use Policy',
    sections: [
      {
        heading: 'Prohibited Conduct',
        body: 'Harassment, spam, fraudulent reviews, impersonation, circumvention of security controls, and unauthorized scraping or automated abuse are strictly prohibited.',
      },
    ],
  },
  {
    slug: 'cancellation-refund',
    title: 'Cancellation & Refund Policy',
    sections: [
      {
        heading: 'Cancellations & Settlement Note',
        body: 'Open or Negotiating requests and Accepted or InProgress jobs may be cancelled with a documented reason. Availync currently records agreed offer amounts in PKR and does not process online payment settlements directly.',
      },
    ],
  },
  {
    slug: 'complaints-disputes',
    title: 'Complaints & Dispute Resolution Policy',
    sections: [
      {
        heading: 'Reporting Issues',
        body: 'Participants can report a conversation or submit moderation feedback. Reports are logged with metadata for authorized admin review without exposing unrelated private conversations.',
      },
    ],
  },
  {
    slug: 'suspension-termination',
    title: 'Account Suspension & Termination Policy',
    sections: [
      {
        heading: 'Account Enforcement',
        body: 'Administrators may deactivate or reactivate accounts for policy violations, safety concerns, or verification failures. Essential account status notifications are always delivered to affected users.',
      },
    ],
  },
];

export default function LegalPages() {
  const { slug } = useParams();
  const navigate = useNavigate();
  const { openPreferences } = useCookieConsent();
  const active = POLICIES.find((p) => p.slug === slug) || POLICIES[0];

  return (
    <div className="container py-5 av-page-enter" style={{ maxWidth: 980 }}>
      <div className="alert alert-warning small mb-4">
        <strong>Notice:</strong> These policy documents are structured drafts prepared for the Availync platform and require formal legal review prior to commercial public launch in Pakistan.
      </div>

      <div className="row g-4 align-items-start">
        <div className="col-12 d-lg-none">
          <div className="av-card p-3">
            <label htmlFor="legal-policy-select" className="form-label small fw-bold mb-2">
              Jump to policy
            </label>
            <select
              id="legal-policy-select"
              className="form-select av-select"
              value={active.slug}
              onChange={(e) => navigate(`/legal/${e.target.value}`)}
            >
              {POLICIES.map((p) => (
                <option key={p.slug} value={p.slug}>
                  {p.title}
                </option>
              ))}
            </select>
            <button type="button" onClick={openPreferences} className="av-btn av-btn-outline btn-sm w-100 mt-3">
              Manage cookie preferences
            </button>
          </div>
        </div>

        <div className="col-lg-4 d-none d-lg-block">
          <div className="av-card p-3 position-sticky" style={{ top: '92px' }}>
            <h2 className="h6 fw-bold mb-3">Legal &amp; Policy Hub</h2>
            <nav aria-label="Legal policies" className="d-flex flex-column gap-1">
              {POLICIES.map((p) => (
                <Link
                  key={p.slug}
                  to={`/legal/${p.slug}`}
                  className={`av-sidebar-item text-decoration-none ${active.slug === p.slug ? 'active' : ''}`}
                  style={{ whiteSpace: 'normal', lineHeight: 1.35 }}
                >
                  {p.title}
                </Link>
              ))}
            </nav>
            <hr />
            <button type="button" onClick={openPreferences} className="av-btn av-btn-outline btn-sm w-100">
              Manage cookie preferences
            </button>
          </div>
        </div>

        <div className="col-lg-8">
          <div className="av-card p-4 p-md-5 av-page-enter">
            <h1 className="av-serif-heading h2 mb-4" style={{ color: 'var(--av-dark)' }}>{active.title}</h1>
            <div className="d-flex flex-column gap-4">
              {active.sections.map((s) => (
                <section key={s.heading}>
                  <h2 className="h6 fw-bold mb-2">{s.heading}</h2>
                  <p className="text-muted mb-0" style={{ lineHeight: 1.65 }}>
                    {s.body}
                  </p>
                </section>
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
