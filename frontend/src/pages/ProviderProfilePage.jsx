import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import StarRating from '../components/StarRating.jsx';
import LocationSelector from '../components/LocationSelector.jsx';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { findAreaCoordinates } from '../data/pakistanLocations.js';
import { useAuth } from '../context/AuthContext.jsx';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { providersApi } from '../services/providersApi.js';
import { formatDateTimePkt, formatPkr, getInitials, toUtcIsoWholeSeconds } from '../utils/formatters.js';

const TABS = ['About', 'Services', 'Photos', 'Reviews', 'Credentials'];

function addHoursClamped(timeStr, hoursToAdd) {
  const [hStr, mStr] = String(timeStr || '10:00').split(':');
  const totalMinutes = (Number(hStr) || 0) * 60 + (Number(mStr) || 0) + hoursToAdd * 60;
  const clamped = Math.min(totalMinutes, 23 * 60 + 59);
  const hh = String(Math.floor(clamped / 60)).padStart(2, '0');
  const mm = String(clamped % 60).padStart(2, '0');
  return `${hh}:${mm}`;
}

export default function ProviderProfilePage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const { user, isAuthenticated } = useAuth();
  const isOwnProfile = Boolean(user?.id) && Number(user.id) === Number(id);

  const [provider, setProvider] = useState(null);
  const [reviewsData, setReviewsData] = useState({ items: [], totalCount: 0 });
  const [activeTab, setActiveTab] = useState('About');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const [selectedServiceId, setSelectedServiceId] = useState('');
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [addressText, setAddressText] = useState('');
  const [dateStr, setDateStr] = useState('');
  const [startTimeStr, setStartTimeStr] = useState('10:00');
  const [endTimeStr, setEndTimeStr] = useState('12:00');
  const [budgetMin, setBudgetMin] = useState('');
  const [budgetMax, setBudgetMax] = useState('');
  const [description, setDescription] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState(null);
  const [submitSuccess, setSubmitSuccess] = useState(null);

  useEffect(() => {
    let cancelled = false;
    queueMicrotask(() => {
      if (cancelled) return;
      setLoading(true);
      setError(null);

      Promise.all([
        providersApi.getPublicProvider(id),
        providersApi.getProviderReviews(id).catch(() => ({ items: [], totalCount: 0 })),
      ])
        .then(([prov, revs]) => {
          if (cancelled) return;
          setProvider(prov);
          setReviewsData(revs || { items: [], totalCount: 0 });
          if (prov?.services?.length > 0) {
            const first = prov.services[0];
            setSelectedServiceId(String(first.providerServiceId || first.id || ''));
          } else if (prov?.listings?.length > 0) {
            const first = prov.listings[0];
            setSelectedServiceId(String(first.providerServiceId || first.id || ''));
          }
        })
        .catch((err) => {
          if (!cancelled) setError(err);
        })
        .finally(() => {
          if (!cancelled) setLoading(false);
        });
    });

    return () => {
      cancelled = true;
    };
  }, [id]);

  const services = provider?.services || provider?.listings || [];
  const portfolio = provider?.portfolio || provider?.portfolioItems || [];
  const displayName = provider?.displayName || provider?.name || `Provider #${id}`;
  const ratingAvg = provider?.ratingAverage ?? provider?.ratingAvg ?? provider?.rating ?? 0;
  const reviewCount = provider?.reviewCount ?? reviewsData.totalCount ?? 0;

  const handleRequestSubmit = async (e) => {
    e.preventDefault();
    setSubmitError(null);
    setSubmitSuccess(null);

    if (!isAuthenticated) {
      navigate('/login');
      return;
    }

    if (!selectedServiceId) {
      setSubmitError('Please select a service listing.');
      return;
    }

    if (!description.trim() || description.trim().length < 5) {
      setSubmitError('Please describe the work needed (at least 5 characters).');
      return;
    }

    if (!selectedCity || !selectedArea) {
      setSubmitError('Please select your city and area.');
      return;
    }

    if (isOwnProfile) {
      setSubmitError('You cannot submit a service request to your own provider listing.');
      return;
    }

    const areaCoords = findAreaCoordinates(selectedCity, selectedArea);
    if (!areaCoords) {
      setSubmitError('Please select a valid city and area.');
      return;
    }
    if (dateStr && (!startTimeStr || !endTimeStr || endTimeStr <= startTimeStr)) {
      setSubmitError('End time must be after start time.');
      return;
    }
    const scheduledStartUtc = dateStr ? toUtcIsoWholeSeconds(dateStr, startTimeStr) : null;
    const scheduledEndUtc = dateStr ? toUtcIsoWholeSeconds(dateStr, endTimeStr) : null;

    setSubmitting(true);
    try {
      const res = await marketplaceApi.createRequest({
        providerServiceId: Number(selectedServiceId),
        description: description.trim(),
        locationLabel: areaCoords.label,
        addressText: addressText.trim() || areaCoords.label,
        latitude: areaCoords.latitude,
        longitude: areaCoords.longitude,
        locationSource: 'Area',
        scheduledStartUtc,
        scheduledEndUtc,
        budgetMin: budgetMin ? Number(budgetMin) : null,
        budgetMax: budgetMax ? Number(budgetMax) : null,
      });
      setSubmitSuccess(
        `Estimate request #${res?.requestId || ''} sent! Track offers in your Customer Dashboard.`
      );
      setDescription('');
    } catch (err) {
      setSubmitError(err);
    } finally {
      setSubmitting(false);
    }
  };

  if (loading) {
    return (
      <div className="container py-5">
        <LoadingState message="Loading provider profile..." />
      </div>
    );
  }

  if (error) {
    return (
      <div className="container py-5">
        <ErrorBanner error={error} />
        <Link to="/search" className="av-btn av-btn-outline av-btn-press mt-2">
          &larr; Back to search
        </Link>
      </div>
    );
  }

  if (!provider) {
    return (
      <div className="container py-5">
        <EmptyState title="Provider not found" description="This provider profile is unavailable." />
      </div>
    );
  }

  return (
    <div className="container py-4 py-md-5 av-page-enter">
      <div className="mb-3">
        <Link to="/search" className="small fw-semibold text-decoration-none" style={{ color: 'var(--av-aubergine)' }}>
          &larr; Back to search results
        </Link>
      </div>

      <div className="row g-4 align-items-start">
        <div className="col-lg-8">
          {/* Clean Profile Hero Card */}
          <div className="av-card p-4 mb-4">
            <div className="d-flex flex-wrap align-items-center gap-3">
              <div
                className="av-avatar flex-shrink-0"
                style={{
                  width: 76,
                  height: 76,
                  fontSize: '1.55rem',
                  background: 'var(--av-gradient-card)',
                  boxShadow: '0 6px 16px rgba(31, 75, 63, 0.16)',
                }}
              >
                {getInitials(displayName)}
              </div>
              <div className="flex-grow-1 min-w-0">
                <div className="d-flex flex-wrap align-items-center gap-2 mb-1">
                  <h1 className="av-serif-heading h2 mb-0" style={{ color: 'var(--av-dark)' }}>
                    {displayName}
                  </h1>
                  <span className="av-tag av-tag-success" style={{ fontSize: '0.72rem' }}>
                    {provider.profileStatus || 'Active'}
                  </span>
                </div>
                <div className="mb-2">
                  <StarRating rating={ratingAvg} count={reviewCount} />
                </div>
                <div className="d-flex flex-wrap gap-2 small">
                  <span className="av-tag av-tag-cream">
                    {provider.completedJobs ?? 0} jobs completed
                  </span>
                  <span className="av-tag av-tag-cream">
                    {provider.areaName || 'Pakistan'}
                    {provider.serviceRadiusKm ? ` (${provider.serviceRadiusKm} km)` : ''}
                  </span>
                  {provider.claimedExperienceYears != null && (
                    <span className="av-tag av-tag-cream">
                      {provider.claimedExperienceYears} yrs experience
                    </span>
                  )}
                </div>
              </div>
            </div>
          </div>

          <div className="d-flex flex-wrap gap-4 border-bottom mb-4" style={{ borderColor: 'var(--av-border)' }}>
            {TABS.map((t) => (
              <button
                key={t}
                type="button"
                onClick={() => setActiveTab(t)}
                className={`av-tab-link ${activeTab === t ? 'active' : ''}`}
              >
                {t}
              </button>
            ))}
          </div>

          {(activeTab === 'About' || activeTab === 'Credentials') && (
            <div className="mb-4">
              <h2 className="h6 fw-bold mb-2">About</h2>
              <p className="text-muted mb-4">
                {provider.bio || 'Local service professional available for scheduled jobs.'}
              </p>

              <div className="row g-4 mb-4">
                <div className="col-md-6">
                  <h3 className="h6 fw-bold mb-2">Overview</h3>
                  <ul className="list-unstyled small d-flex flex-column gap-1 text-muted">
                    <li>{provider.completedJobs ?? 0} Availync jobs completed</li>
                    <li>
                      Serves {provider.areaName || 'Pakistan'}
                      {provider.serviceRadiusKm ? ` (up to ${provider.serviceRadiusKm} km)` : ''}
                    </li>
                    <li>Verified active account</li>
                  </ul>
                </div>
                <div className="col-md-6">
                  <h3 className="h6 fw-bold mb-2">Prices</h3>
                  {services.length === 0 ? (
                    <p className="small text-muted">No published service listings yet.</p>
                  ) : (
                    <ul className="list-unstyled small d-flex flex-column gap-1 text-muted">
                      {services.map((s, i) => (
                        <li key={s.providerServiceId || s.id || i}>
                          <span className="fw-semibold text-dark">{s.categoryName || s.title}:</span>{' '}
                          {s.basePrice != null ? `from ${formatPkr(s.basePrice)}` : 'quote required'}
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </div>
            </div>
          )}

          {(activeTab === 'About' || activeTab === 'Services') && services.length > 0 && (
            <div className="mb-4">
              <h2 className="h6 fw-bold mb-2">Services</h2>
              <div className="d-flex flex-column gap-2">
                {services.map((s, idx) => (
                  <div key={s.providerServiceId || s.id || idx} className="av-card p-3">
                    <div className="d-flex justify-content-between align-items-center">
                      <div className="fw-bold">{s.categoryName || s.title}</div>
                      <span className="av-tag av-tag-aubergine">
                        {s.basePrice != null ? formatPkr(s.basePrice) : 'Quote required'}
                      </span>
                    </div>
                    {s.description && <p className="small text-muted mb-0 mt-1">{s.description}</p>}
                  </div>
                ))}
              </div>
            </div>
          )}

          {(activeTab === 'About' || activeTab === 'Photos') && (
            <div className="mb-4">
              <h2 className="h6 fw-bold mb-1">Portfolio</h2>
              <p className="small text-muted mb-3">Provider-submitted, not verified by Availync.</p>
              {portfolio.length === 0 ? (
                <div className="av-card p-3 small text-muted">No portfolio items added yet.</div>
              ) : (
                <div className="row g-3">
                  {portfolio.map((item, idx) => (
                    <div key={item.portfolioItemId || item.id || idx} className="col-md-6">
                      <div className="av-card overflow-hidden h-100 d-flex flex-column">
                        {item.imageUrl && (
                          <img
                            src={item.imageUrl}
                            alt={item.title || 'Portfolio work'}
                            style={{ width: '100%', height: 170, objectFit: 'cover' }}
                          />
                        )}
                        <div className="p-3">
                          <div className="fw-bold small mb-1">{item.title}</div>
                          {item.description && <p className="small text-muted mb-0">{item.description}</p>}
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          {(activeTab === 'About' || activeTab === 'Reviews') && (
            <div className="mb-4">
              <h2 className="h6 fw-bold mb-3">Reviews ({reviewsData.totalCount || 0})</h2>
              {reviewsData.items?.length === 0 ? (
                <div className="av-card p-3 small text-muted">No reviews yet.</div>
              ) : (
                <div className="d-flex flex-column gap-3">
                  {reviewsData.items.map((rev) => (
                    <div key={rev.reviewId} className="av-card p-3">
                      <div className="d-flex align-items-center justify-content-between mb-1">
                        <div className="d-flex align-items-center gap-2">
                          <span className="fw-bold small">{rev.customerName || 'Customer'}</span>
                          <StarRating rating={rev.rating} showLabel={false} />
                        </div>
                        <span className="small text-muted">Hired on Availync</span>
                      </div>
                      {rev.comment && <p className="small mb-0 text-dark">{rev.comment}</p>}
                      <div className="small text-muted mt-1">{formatDateTimePkt(rev.createdAtUtc)}</div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}
        </div>

        <div className="col-lg-4">
          <div className="av-card overflow-hidden position-sticky" style={{ top: 88 }}>
            <div className="av-card-gradient p-4" style={{ borderRadius: 0 }}>
              <div className="small opacity-75">Free quotes &middot; Direct booking</div>
              <h2 className="av-serif-heading h5 mb-0 mt-1 text-white">Request an estimate</h2>
            </div>

            <div className="p-4">
            {isOwnProfile ? (
              <div className="p-3 rounded-3 small text-muted text-center" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
                This is your public provider profile. Customers see the booking form here.
              </div>
            ) : (
            <form onSubmit={handleRequestSubmit} className="d-flex flex-column gap-3">
              <div>
                <label htmlFor="req-service" className="form-label small fw-semibold mb-1">
                  Service
                </label>
                <select
                  id="req-service"
                  className="form-select av-select av-input-rounded"
                  value={selectedServiceId}
                  onChange={(e) => setSelectedServiceId(e.target.value)}
                >
                  {services.length === 0 && <option value="">No active listings</option>}
                  {services.map((s) => {
                    const sid = s.providerServiceId || s.id;
                    return (
                      <option key={sid} value={sid}>
                        {s.categoryName || s.title} ({s.basePrice != null ? formatPkr(s.basePrice) : 'Quote'})
                      </option>
                    );
                  })}
                </select>
              </div>

              <LocationSelector
                city={selectedCity}
                area={selectedArea}
                required
                compact
                onChange={(loc) => {
                  setSelectedCity(loc.city);
                  setSelectedArea(loc.area);
                }}
              />

              <div>
                <label htmlFor="req-address" className="form-label small fw-semibold mb-1">
                  Address or landmark
                </label>
                <input
                  id="req-address"
                  type="text"
                  className="av-input av-input-rounded"
                  placeholder="Street, sector, or city"
                  value={addressText}
                  onChange={(e) => setAddressText(e.target.value)}
                />
              </div>

              <div>
                <label htmlFor="req-desc" className="form-label small fw-semibold mb-1">
                  Problem description
                </label>
                <textarea
                  id="req-desc"
                  rows={3}
                  className="av-textarea"
                  placeholder="Describe the issue and what needs to be done..."
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                />
              </div>

              <div className="row g-2">
                <div className="col-12">
                  <label htmlFor="req-date" className="form-label small fw-semibold mb-1">
                    Preferred date
                  </label>
                  <input
                    id="req-date"
                    type="date"
                    className="av-input av-input-rounded"
                    value={dateStr}
                    onChange={(e) => setDateStr(e.target.value)}
                  />
                </div>
                <div className="col-6">
                  <label htmlFor="req-time" className="form-label small fw-semibold mb-1">
                    Start time (PKT)
                  </label>
                  <input
                    id="req-time"
                    type="time"
                    className="av-input av-input-rounded"
                    value={startTimeStr}
                    onChange={(e) => {
                      const nextStart = e.target.value;
                      setStartTimeStr(nextStart);
                      if (nextStart) {
                        setEndTimeStr(addHoursClamped(nextStart, 2));
                      }
                    }}
                  />
                </div>
                <div className="col-6">
                  <label htmlFor="req-end-time" className="form-label small fw-semibold mb-1">
                    End time (PKT)
                  </label>
                  <input
                    id="req-end-time"
                    type="time"
                    className="av-input av-input-rounded"
                    value={endTimeStr}
                    onChange={(e) => setEndTimeStr(e.target.value)}
                  />
                </div>
              </div>

              <div className="row g-2">
                <div className="col-6">
                  <input
                    type="number"
                    min="0"
                    placeholder="Min PKR"
                    className="av-input av-input-rounded"
                    value={budgetMin}
                    onChange={(e) => setBudgetMin(e.target.value)}
                    aria-label="Minimum budget in PKR"
                  />
                </div>
                <div className="col-6">
                  <input
                    type="number"
                    min="0"
                    placeholder="Max PKR"
                    className="av-input av-input-rounded"
                    value={budgetMax}
                    onChange={(e) => setBudgetMax(e.target.value)}
                    aria-label="Maximum budget in PKR"
                  />
                </div>
              </div>

              <ErrorBanner error={submitError} />
              {submitSuccess && (
                <div
                  className="p-3 rounded-3 small fw-medium"
                  style={{ backgroundColor: 'var(--av-success-soft)', color: 'var(--av-success)' }}
                >
                  {submitSuccess}
                </div>
              )}

              <button
                type="submit"
                disabled={submitting || services.length === 0}
                className="av-btn av-btn-aubergine av-btn-press w-100"
              >
                {isAuthenticated
                  ? submitting
                    ? 'Sending request...'
                    : 'Request estimate'
                  : 'Log in to request estimate'}
              </button>
            </form>
            )}

            <div
              className="mt-3 p-3 rounded-3 small text-muted text-center"
              style={{ backgroundColor: 'var(--av-cream-alt)' }}
            >
              Reviews come only from completed Availync jobs.
            </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

// Renders public provider profiles, reviews, portfolio items, and editable start/end-time booking requests.
