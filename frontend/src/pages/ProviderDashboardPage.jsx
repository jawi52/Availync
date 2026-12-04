import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import AvailyncMap from '../components/AvailyncMap.jsx';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { availabilityApi } from '../services/availabilityApi.js';
import { locationsApi } from '../services/locationsApi.js';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { providersApi } from '../services/providersApi.js';
import { DAYS_OF_WEEK, formatDateTimePkt, formatPkr } from '../utils/formatters.js';

export default function ProviderDashboardPage({ initialTab = 'overview' }) {
  const { user } = useAuth();
  const [summary, setSummary] = useState(null);
  const [profile, setProfile] = useState(null);
  const [rules, setRules] = useState([]);
  const [inbox, setInbox] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [actionError, setActionError] = useState(null);

  const [offerReqId, setOfferReqId] = useState(null);
  const [offerPrice, setOfferPrice] = useState('');
  const [offerNotes, setOfferNotes] = useState('');
  const [directionsData, setDirectionsData] = useState(null);
  const [directionsLoadingId, setDirectionsLoadingId] = useState(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [dash, prof, ruleList, reqInbox, jobList] = await Promise.all([
        marketplaceApi.getProviderDashboard(),
        providersApi.getMyProfile().catch(() => null),
        availabilityApi.getRules().catch(() => []),
        marketplaceApi.getInboxRequests(1, 20).catch(() => ({ items: [] })),
        marketplaceApi.getMyJobs(1, 20).catch(() => ({ items: [] })),
      ]);
      setSummary(dash);
      setProfile(prof);
      setRules(Array.isArray(ruleList) ? ruleList : []);
      setInbox(reqInbox?.items || []);
      setJobs(jobList?.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      loadData();
    }, 0);
    return () => clearTimeout(id);
  }, [loadData]);

  const handleSendOffer = async (e) => {
    e.preventDefault();
    if (!offerReqId) return;
    setActionError(null);
    try {
      const reqObj = inbox.find((r) => (r.requestId || r.id) === offerReqId);
      const startUtc = reqObj?.scheduledStartUtc || new Date(Date.now() + 86400000).toISOString().replace(/\.\d{3}Z$/, 'Z');
      const endUtc = reqObj?.scheduledEndUtc || new Date(Date.now() + 90000000).toISOString().replace(/\.\d{3}Z$/, 'Z');
      await marketplaceApi.submitOffer(offerReqId, {
        proposedPrice: Number(offerPrice),
        proposedStartUtc: startUtc,
        proposedEndUtc: endUtc,
        notes: offerNotes.trim() || null,
      });
      setOfferReqId(null);
      setOfferPrice('');
      setOfferNotes('');
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleJobAction = async (jobId, action) => {
    setActionError(null);
    try {
      if (action === 'start') await marketplaceApi.startJob(jobId);
      else if (action === 'complete') await marketplaceApi.completeJob(jobId);
      else if (action === 'cancel') await marketplaceApi.cancelJob(jobId, 'Cancelled by provider');
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleStartDirections = (jobId) => {
    setActionError(null);
    setDirectionsLoadingId(jobId);

    const fetchRoute = async (originLat = null, originLng = null) => {
      try {
        const res = await locationsApi.getJobDirections(jobId, originLat, originLng);
        setDirectionsData({ jobId, ...res });
      } catch (err) {
        setActionError(err);
      } finally {
        setDirectionsLoadingId(null);
      }
    };

    if (navigator.geolocation) {
      navigator.geolocation.getCurrentPosition(
        (pos) => fetchRoute(pos.coords.latitude, pos.coords.longitude),
        () => fetchRoute(null, null),
        { enableHighAccuracy: true, timeout: 8000 }
      );
    } else {
      fetchRoute(null, null);
    }
  };

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="h3 fw-bold mb-1">
            {initialTab === 'requests'
              ? 'Incoming requests'
              : initialTab === 'jobs'
                ? 'Provider jobs'
                : 'Dashboard'}
          </h1>
          <p className="text-muted small mb-0">
            Welcome back, {user?.displayName || 'Provider'}.
          </p>
        </div>
        <div className="d-flex gap-2">
          <Link to="/provider/listings" className="av-btn av-btn-aubergine av-btn-press">
            Add listing
          </Link>
          <Link to="/provider/availability" className="av-btn av-btn-outline av-btn-press">
            Edit availability
          </Link>
        </div>
      </div>

      {loading && <LoadingState message="Loading provider dashboard..." />}
      <ErrorBanner error={error} onRetry={loadData} />
      <ErrorBanner error={actionError} />

      {!loading && !error && (
        <>
          {initialTab === 'overview' && (
            <div className="row g-3 mb-4">
              <div className="col-6 col-lg-3">
                <div className="av-card-gradient p-3 p-md-4 h-100">
                  <div className="small mb-2" style={{ color: 'rgba(255,255,255,0.85)' }}>
                    Total jobs
                  </div>
                  <div className="display-6 fw-bold mb-1">{summary?.totalJobs ?? 0}</div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.8)' }}>
                    on Availync
                  </div>
                </div>
              </div>
              <div className="col-6 col-lg-3">
                <div className="av-card p-3 p-md-4 h-100">
                  <div className="small text-muted mb-2">Completed</div>
                  <div className="display-6 fw-bold mb-1">{summary?.completedJobs ?? 0}</div>
                  <div className="small text-muted">jobs</div>
                </div>
              </div>
              <div className="col-6 col-lg-3">
                <div className="av-card p-3 p-md-4 h-100">
                  <div className="small text-muted mb-2">Open requests</div>
                  <div className="display-6 fw-bold mb-1">{summary?.openRequests ?? 0}</div>
                  <div className="small text-muted">need a reply</div>
                </div>
              </div>
              <div className="col-6 col-lg-3">
                <div className="av-card p-3 p-md-4 h-100">
                  <div className="small text-muted mb-2">Completed value</div>
                  <div className="h3 fw-bold mb-1">{formatPkr(summary?.completedJobValuePkr ?? 0)}</div>
                  <div className="small text-muted">gross agreed offers</div>
                </div>
              </div>
            </div>
          )}

          {initialTab === 'overview' && (
            <div className="row g-3 mb-4">
              <div className="col-lg-4">
                <div className="av-card p-4 h-100">
                  <h2 className="h6 fw-bold mb-3">Weekly availability</h2>
                  <div className="av-avail-bars">
                    {DAYS_OF_WEEK.map((d) => {
                      const dayRules = rules.filter((r) => r.dayOfWeek === d.value);
                      const totalMins = dayRules.reduce((acc, r) => acc + (r.endMinute - r.startMinute), 0);
                      const pct = totalMins > 0 ? Math.min(100, Math.max(30, Math.round((totalMins / 600) * 100))) : 0;
                      return (
                        <div key={d.value} className="av-avail-bar-col">
                          <div
                            className={`av-avail-bar ${totalMins === 0 ? 'is-off' : ''}`}
                            style={{ height: `${pct}%` }}
                            title={`${d.label}: ${totalMins > 0 ? `${Math.round(totalMins / 60)} hrs` : 'Off'}`}
                          />
                          <span className="small text-muted">{d.short}</span>
                        </div>
                      );
                    })}
                  </div>
                </div>
              </div>

              <div className="col-lg-4">
                <div className="av-card p-4 h-100">
                  <h2 className="h6 fw-bold mb-3">Incoming requests</h2>
                  {inbox.length === 0 ? (
                    <p className="small text-muted mb-0">No incoming requests right now.</p>
                  ) : (
                    <div className="d-flex flex-column gap-3">
                      {inbox.slice(0, 4).map((r) => {
                        const rid = r.requestId || r.id;
                        return (
                          <div key={rid} className="border-bottom pb-2" style={{ borderColor: 'var(--av-border)' }}>
                            <div className="d-flex justify-content-between align-items-start gap-2">
                              <div>
                                <div className="fw-bold small">{r.description}</div>
                                <div className="small text-muted">{r.locationLabel || 'Customer request'}</div>
                              </div>
                              <span className="av-tag av-tag-amber">{r.status}</span>
                            </div>
                            {r.status === 'Open' && (
                              <button
                                type="button"
                                onClick={() => setOfferReqId(rid)}
                                className="btn btn-link p-0 small fw-semibold text-decoration-none mt-1"
                                style={{ color: 'var(--av-coral)' }}
                              >
                                Send offer &rarr;
                              </button>
                            )}
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>
              </div>

              <div className="col-lg-4">
                <div className="av-card-dark p-4 h-100 d-flex flex-column justify-content-between">
                  <div>
                    <h2 className="h5 fw-bold mb-2">
                      Profile status: {profile?.profileStatus || 'Active'}
                    </h2>
                    <p className="small mb-3" style={{ color: 'rgba(255,255,255,0.8)' }}>
                      A draft profile cannot be activated until it has a listing and availability.
                    </p>
                  </div>
                  {user?.id && (
                    <Link to={`/providers/${user.id}`} className="av-btn av-btn-white av-btn-press align-self-start">
                      View public profile
                    </Link>
                  )}
                </div>
              </div>
            </div>
          )}

          {initialTab === 'requests' && (
            <div className="av-card p-4 mb-4">
              <h2 className="h6 fw-bold mb-3">All incoming requests</h2>
              {inbox.length === 0 ? (
                <EmptyState title="Inbox empty" description="No customer requests have arrived yet." />
              ) : (
                <div className="d-flex flex-column gap-3">
                  {inbox.map((r) => {
                    const rid = r.requestId || r.id;
                    return (
                      <div key={rid} className="p-3 rounded-3 border" style={{ borderColor: 'var(--av-border)' }}>
                        <div className="d-flex justify-content-between align-items-start gap-2">
                          <div>
                            <div className="fw-bold">{r.description}</div>
                            <div className="small text-muted">
                              {r.locationLabel} &middot; {formatDateTimePkt(r.scheduledStartUtc)}
                            </div>
                          </div>
                          <span className="av-tag av-tag-amber">{r.status}</span>
                        </div>
                        <div className="d-flex flex-wrap gap-2 mt-2">
                          {r.status === 'Open' && (
                            <button
                              type="button"
                              onClick={() => setOfferReqId(rid)}
                              className="av-btn av-btn-aubergine av-btn-press btn-sm"
                            >
                              Send offer
                            </button>
                          )}
                          {r.conversationId && r.conversationStatus !== 'Cleared' && (
                            <Link
                              to={`/messages/${r.conversationId}`}
                              className="av-btn av-btn-outline btn-sm"
                            >
                              Message customer
                            </Link>
                          )}
                          {r.conversationStatus === 'Cleared' && (
                            <span className="av-badge av-badge-neutral">Chat cleared</span>
                          )}
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </div>
          )}

          {offerReqId && (
            <div className="av-card p-4 mb-4">
              <h2 className="h6 fw-bold mb-3">Send offer for Request #{offerReqId}</h2>
              <form onSubmit={handleSendOffer} className="row g-2 align-items-end">
                <div className="col-md-4">
                  <label className="form-label small fw-semibold">Proposed price (PKR)</label>
                  <input
                    type="number"
                    required
                    min="1"
                    className="av-input av-input-rounded"
                    value={offerPrice}
                    onChange={(e) => setOfferPrice(e.target.value)}
                  />
                </div>
                <div className="col-md-5">
                  <label className="form-label small fw-semibold">Notes (optional)</label>
                  <input
                    type="text"
                    className="av-input av-input-rounded"
                    placeholder="Includes inspection..."
                    value={offerNotes}
                    onChange={(e) => setOfferNotes(e.target.value)}
                  />
                </div>
                <div className="col-md-3 d-flex gap-2">
                  <button type="submit" className="av-btn av-btn-coral av-btn-press btn-sm">
                    Send offer
                  </button>
                  <button
                    type="button"
                    onClick={() => setOfferReqId(null)}
                    className="av-btn av-btn-ghost btn-sm"
                  >
                    Cancel
                  </button>
                </div>
              </form>
            </div>
          )}

          <div className="av-card p-4">
            <h2 className="h6 fw-bold mb-3">Upcoming & active jobs</h2>
            {jobs.length === 0 ? (
              <p className="small text-muted mb-0">No jobs scheduled yet.</p>
            ) : (
              <div className="d-flex flex-column gap-2">
                {jobs.map((j) => {
                  const jid = j.jobId || j.id;
                  return (
                    <div
                      key={jid}
                      className="d-flex flex-wrap align-items-center justify-content-between gap-3 py-2 border-bottom"
                      style={{ borderColor: 'var(--av-border)' }}
                    >
                      <div>
                        <div className="fw-bold small">
                          {j.categoryName || 'Job'} &middot; {formatDateTimePkt(j.scheduledStartUtc)}
                        </div>
                        <div className="small text-muted">
                          {j.customerName} &middot; {formatPkr(j.agreedPrice)}
                        </div>
                      </div>
                      <div className="d-flex align-items-center gap-2">
                        <span className="av-tag av-tag-cream">{j.status}</span>
                        {j.conversationId && j.conversationStatus !== 'Cleared' && (
                          <Link
                            to={`/messages/${j.conversationId}`}
                            className="av-btn av-btn-outline py-1 px-2"
                            style={{ fontSize: '0.78rem' }}
                          >
                            Message
                          </Link>
                        )}
                        {(j.status === 'Accepted' || j.status === 'InProgress') && (
                          <button
                            type="button"
                            onClick={() => handleStartDirections(jid)}
                            disabled={directionsLoadingId === jid}
                            className="av-btn av-btn-outline btn-sm py-1 px-2"
                            style={{ fontSize: '0.78rem' }}
                          >
                            {directionsLoadingId === jid ? 'Routing...' : 'Start Directions'}
                          </button>
                        )}
                        {j.status === 'Accepted' && (
                          <button
                            type="button"
                            onClick={() => handleJobAction(jid, 'start')}
                            className="av-btn av-btn-aubergine btn-sm py-1 px-2"
                            style={{ fontSize: '0.78rem' }}
                          >
                            Start
                          </button>
                        )}
                        {j.status === 'InProgress' && (
                          <button
                            type="button"
                            onClick={() => handleJobAction(jid, 'complete')}
                            className="av-btn av-btn-coral btn-sm py-1 px-2"
                            style={{ fontSize: '0.78rem' }}
                          >
                            Complete
                          </button>
                        )}
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </div>

          {directionsData && (
            <div className="av-card p-4 mt-4">
              <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
                <div>
                  <h2 className="h6 fw-bold mb-1">Directions to Job #{directionsData.jobId}</h2>
                  <div className="small text-muted">
                    Destination: {directionsData.destinationAddress || directionsData.destinationLabel || 'Confirmed location'} &middot;{' '}
                    <strong>{directionsData.distanceKm} km</strong> (~{directionsData.durationMinutes} min) &middot;{' '}
                    <span className="av-badge av-badge-neutral">{directionsData.routingSource}</span>
                  </div>
                  {directionsData.originSource === 'ProviderProfileFallback' && (
                    <div className="small text-warning mt-1">
                      Using registered provider base location (browser GPS unavailable).
                    </div>
                  )}
                </div>
                <div className="d-flex gap-2">
                  <a
                    href={`https://www.openstreetmap.org/directions?engine=fossgis_osrm_car&route=${directionsData.originLatitude}%2C${directionsData.originLongitude}%3B${directionsData.destinationLatitude}%2C${directionsData.destinationLongitude}`}
                    target="_blank"
                    rel="noreferrer"
                    className="av-btn av-btn-outline btn-sm"
                  >
                    Open in OpenStreetMap
                  </a>
                  <button
                    type="button"
                    className="av-btn av-btn-ghost btn-sm"
                    onClick={() => setDirectionsData(null)}
                  >
                    Close
                  </button>
                </div>
              </div>
              <AvailyncMap
                center={{ lat: directionsData.destinationLatitude, lng: directionsData.destinationLongitude }}
                zoom={12}
                destinationPin={{
                  lat: directionsData.destinationLatitude,
                  lng: directionsData.destinationLongitude,
                  label: directionsData.destinationAddress || directionsData.destinationLabel || 'Job destination',
                }}
                markers={[
                  {
                    id: 'origin',
                    lat: directionsData.originLatitude,
                    lng: directionsData.originLongitude,
                    title: directionsData.originSource === 'BrowserGPS' ? 'Your GPS location' : 'Registered provider base',
                  },
                ]}
                routeGeometry={directionsData.routeGeometry}
                height={320}
              />
            </div>
          )}
        </>
      )}
    </div>
  );
}
