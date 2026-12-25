import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import LiveNavigationPanel from '../components/LiveNavigationPanel.jsx';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { availabilityApi } from '../services/availabilityApi.js';
import { locationsApi } from '../services/locationsApi.js';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { providersApi } from '../services/providersApi.js';
import { DAYS_OF_WEEK, defaultNextWeekdayWindowUtc, formatDateTimePkt, formatPkr, getInitials } from '../utils/formatters.js';

function ArrowUpRightIcon({ size = 14 }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <line x1="7" y1="17" x2="17" y2="7" />
      <polyline points="7 7 17 7 17 17" />
    </svg>
  );
}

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
  const [actionSuccess, setActionSuccess] = useState('');
  const [isDraftMode, setIsDraftMode] = useState(false);

  const [offerReqId, setOfferReqId] = useState(null);
  const [offerPrice, setOfferPrice] = useState('');
  const [offerNotes, setOfferNotes] = useState('');
  const [offerSubmitting, setOfferSubmitting] = useState(false);

  const [negotiationDetail, setNegotiationDetail] = useState(null);
  const [counterOfferId, setCounterOfferId] = useState(null);
  const [counterPrice, setCounterPrice] = useState('');
  const [counterNotes, setCounterNotes] = useState('');

  const [cancelJobId, setCancelJobId] = useState(null);
  const [cancelReason, setCancelReason] = useState('');
  const [busyJobId, setBusyJobId] = useState(null);

  const [directionsData, setDirectionsData] = useState(null);
  const [directionsLoadingId, setDirectionsLoadingId] = useState(null);
  const [jobFilter, setJobFilter] = useState('all');

  const currentUserId = user?.id != null ? Number(user.id) : null;

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    setSummary(null);
    setProfile(null);
    setRules([]);
    setInbox([]);
    setJobs([]);
    try {
      const prof = await providersApi.getMyProfile().catch((err) => {
        if (err?.status === 404) return null;
        throw err;
      });
      setProfile(prof);

      const draft = !prof || prof.profileStatus !== 'Active';
      setIsDraftMode(draft);

      const [ruleList, jobList] = await Promise.all([
        prof ? availabilityApi.getRules() : Promise.resolve([]),
        marketplaceApi.getMyJobs(1, 50, '', 'provider'),
      ]);
      setRules(Array.isArray(ruleList) ? ruleList : []);
      const rawJobs = jobList?.items || [];
      const providerOnlyJobs =
        currentUserId == null
          ? rawJobs
          : rawJobs.filter((j) => Number(j.providerUserId) === currentUserId);
      setJobs(providerOnlyJobs);

      if (!draft) {
        const [dash, reqInbox] = await Promise.all([
          marketplaceApi.getProviderDashboard(),
          marketplaceApi.getInboxRequests(1, 50),
        ]);
        setSummary(dash);
        setInbox(reqInbox?.items || []);
      } else {
        setSummary(null);
        setInbox([]);
      }
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, [currentUserId]);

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
    setActionSuccess('');
    setOfferSubmitting(true);
    try {
      const reqObj = inbox.find((r) => (r.requestId || r.id) === offerReqId);
      const fallbackWin = defaultNextWeekdayWindowUtc();
      const ensureUtcIso = (val, fallback) => {
        if (!val) return fallback;
        const s = String(val);
        return /[Z+-]\d{0,2}:?\d{0,2}$/.test(s) ? s : `${s}Z`;
      };
      const startUtc = ensureUtcIso(reqObj?.scheduledStartUtc, fallbackWin.start);
      const endUtc = ensureUtcIso(reqObj?.scheduledEndUtc, fallbackWin.end);
      await marketplaceApi.submitOffer(offerReqId, {
        priceAmount: Number(offerPrice),
        proposedStartUtc: startUtc,
        proposedEndUtc: endUtc,
        scopeDescription: offerNotes.trim() || reqObj?.description || 'Service offer',
      });
      setOfferReqId(null);
      setOfferPrice('');
      setOfferNotes('');
      setActionSuccess('Offer submitted successfully.');
      await loadData();
    } catch (err) {
      setActionError(err);
    } finally {
      setOfferSubmitting(false);
    }
  };

  const handleOpenNegotiation = async (reqId) => {
    setActionError(null);
    try {
      const detail = await marketplaceApi.getRequestDetail(reqId);
      setNegotiationDetail(detail);
      setCounterOfferId(null);
    } catch (err) {
      setActionError(err);
    }
  };

  const handleOfferAction = async (offerId, action) => {
    setActionError(null);
    setActionSuccess('');
    try {
      if (action === 'accept') {
        await marketplaceApi.acceptOffer(offerId);
        setActionSuccess('Offer accepted and job booked.');
        setNegotiationDetail(null);
      } else if (action === 'reject') {
        await marketplaceApi.rejectOffer(offerId);
        setActionSuccess('Offer rejected.');
        setNegotiationDetail(null);
      } else if (action === 'withdraw') {
        await marketplaceApi.withdrawOffer(offerId);
        setActionSuccess('Offer withdrawn.');
        setNegotiationDetail(null);
      } else if (action === 'counter') {
        const targetOffer = negotiationDetail?.offers?.find((o) => (o.offerId || o.id) === offerId);
        const fallbackWin = defaultNextWeekdayWindowUtc();
        const ensureUtcIso = (val, fallback) => {
          if (!val) return fallback;
          const s = String(val);
          return /[Z+-]\d{0,2}:?\d{0,2}$/.test(s) ? s : `${s}Z`;
        };
        await marketplaceApi.counterOffer(offerId, {
          priceAmount: Number(counterPrice),
          proposedStartUtc: ensureUtcIso(targetOffer?.proposedStartUtc, fallbackWin.start),
          proposedEndUtc: ensureUtcIso(targetOffer?.proposedEndUtc, fallbackWin.end),
          scopeDescription: counterNotes.trim() || targetOffer?.scopeDescription || 'Provider counteroffer',
        });
        setCounterOfferId(null);
        setCounterPrice('');
        setCounterNotes('');
        setActionSuccess('Counteroffer sent.');
        if (negotiationDetail?.request?.requestId) {
          const refreshed = await marketplaceApi.getRequestDetail(negotiationDetail.request.requestId);
          setNegotiationDetail(refreshed);
        }
      }
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleJobAction = async (jobId, action, reasonText = '') => {
    setActionError(null);
    setActionSuccess('');
    setBusyJobId(jobId);
    try {
      if (action === 'start') {
        await marketplaceApi.startJob(jobId);
        setActionSuccess(`Job #${jobId} started.`);
      } else if (action === 'complete') {
        await marketplaceApi.completeJob(jobId);
        setActionSuccess(`Job #${jobId} marked completed.`);
      } else if (action === 'cancel') {
        await marketplaceApi.cancelJob(jobId, reasonText.trim() || 'Cancelled by provider');
        setCancelJobId(null);
        setCancelReason('');
        setActionSuccess(`Job #${jobId} cancelled.`);
      }
      await loadData();
    } catch (err) {
      setActionError(err);
    } finally {
      setBusyJobId(null);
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

  const completedJobs = useMemo(() => jobs.filter((j) => j.status === 'Completed'), [jobs]);
  const activeJobs = useMemo(
    () => jobs.filter((j) => j.status === 'Accepted' || j.status === 'InProgress'),
    [jobs]
  );
  const visibleJobs = useMemo(() => {
    if (jobFilter === 'completed') return completedJobs;
    if (jobFilter === 'active') return activeJobs;
    return jobs;
  }, [jobFilter, jobs, completedJobs, activeJobs]);

  const totalJobsCount = summary?.totalJobs ?? jobs.length;
  const completedCount = summary?.completedJobs ?? completedJobs.length;
  const activeCount = activeJobs.length;
  const openReqCount = summary?.openRequests ?? inbox.filter((r) => r.status === 'Open').length;
  const grossEarnings = summary?.completedJobValuePkr ?? completedJobs.reduce((acc, j) => acc + (Number(j.agreedPrice) || 0), 0);

  const totalPipeline = Math.max(1, completedCount + activeCount + openReqCount);
  const completionPct = Math.round((completedCount / totalPipeline) * 100);
  const activePct = Math.round((activeCount / totalPipeline) * 100);
  const arcLen = 219.91;
  const completedArc = (completionPct / 100) * arcLen;
  const activeArc = (activePct / 100) * arcLen;

  return (
    <div className="av-page-enter">
      {/* Header */}
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            {initialTab === 'requests'
              ? 'Incoming requests'
              : initialTab === 'jobs'
                ? 'Provider jobs'
                : 'Provider dashboard'}
          </h1>
          <p className="text-muted small mb-0">
            Welcome back, {user?.displayName || 'Provider'}. Manage your leads, availability, and active jobs.
          </p>
        </div>
        <div className="d-flex flex-wrap gap-2">
          <Link to="/provider/listings" className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">
            + Add listing
          </Link>
          <Link to="/provider/availability" className="av-btn av-btn-outline av-btn-press btn-sm px-3">
            Edit availability
          </Link>
        </div>
      </div>

      {loading && <LoadingState message="Loading provider dashboard..." />}
      <ErrorBanner error={error} onRetry={loadData} />
      <ErrorBanner error={actionError} />
      {actionSuccess && (
        <div className="alert alert-success py-2 small" role="status">
          {actionSuccess}
        </div>
      )}
      {!loading && !error && isDraftMode && (
        <div className="alert alert-warning d-flex flex-wrap align-items-center justify-content-between gap-2 mb-4" role="status">
          <div className="small">
            <strong>Profile status: {profile?.profileStatus || 'Not created'}</strong> —{' '}
            {profile?.profileStatus === 'Suspended'
              ? 'Your provider profile is currently suspended.'
              : 'Add at least one active listing and weekly availability rules to activate your profile and receive customer requests.'}
          </div>
          {profile?.profileStatus !== 'Suspended' && (
            <div className="d-flex gap-2">
              <Link to="/provider/listings" className="av-btn av-btn-aubergine btn-sm">
                Manage listings
              </Link>
              <Link to="/provider/availability" className="av-btn av-btn-outline btn-sm">
                Set availability
              </Link>
            </div>
          )}
        </div>
      )}

      {!loading && !error && (
        <>
          {initialTab === 'overview' && (
            <>
              {/* Row 1: 4 Donezo KPI Cards */}
              <div className="row g-3 mb-4">
                <div className="col-6 col-lg-3">
                  <div className="av-card-gradient p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold" style={{ color: 'rgba(255,255,255,0.9)' }}>
                        Completed Value
                      </span>
                      <Link
                        to="/provider/jobs"
                        className="av-kpi-arrow bg-white text-decoration-none"
                        style={{ color: 'var(--av-aubergine)' }}
                        aria-label="View provider jobs"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="fw-bold mb-2 text-white text-nowrap" style={{ fontSize: 'clamp(1.3rem, 2vw, 1.8rem)', lineHeight: 1.15 }}>
                      {formatPkr(grossEarnings)}
                    </div>
                    <div className="small" style={{ color: 'rgba(255,255,255,0.82)', fontSize: '0.75rem' }}>
                      gross agreed offers
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Total Jobs</span>
                      <Link
                        to="/provider/jobs"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View all jobs"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {totalJobsCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      {activeCount} active right now
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Completed</span>
                      <Link
                        to="/provider/jobs"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View completed jobs"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-aubergine)' }}>
                      {completedCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      finished services
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Open Requests</span>
                      <Link
                        to="/provider/requests"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View incoming requests"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {openReqCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      need a reply
                    </div>
                  </div>
                </div>
              </div>

              {/* Row 2: Weekly Availability (5) + Incoming Requests (4) + Wavy Profile Status (3) */}
              <div className="row g-3 mb-4">
                <div className="col-lg-5">
                  <div className="av-card p-4 h-100 d-flex flex-column">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-2">
                      <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        Weekly Availability
                      </h2>
                      <Link to="/provider/availability" className="small text-decoration-none fw-semibold" style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}>
                        Configure &rarr;
                      </Link>
                    </div>

                    <div className="d-flex align-items-end justify-content-between gap-2 pt-4 mt-auto" style={{ height: 185 }}>
                      {DAYS_OF_WEEK.map((d) => {
                        const dayRules = rules.filter((r) => r.dayOfWeek === d.value);
                        const totalMins = dayRules.reduce((acc, r) => acc + (r.endMinute - r.startMinute), 0);
                        const isOff = totalMins === 0;
                        const pct = isOff ? 55 : Math.min(100, Math.max(30, Math.round((totalMins / 600) * 100)));
                        return (
                          <div
                            key={d.value}
                            className="flex-fill d-flex flex-column align-items-center h-100 justify-content-end"
                            title={`${d.label}: ${totalMins > 0 ? `${Math.round(totalMins / 60)} hrs` : 'Off'}`}
                          >
                            <div
                              className={isOff ? 'av-bar-striped' : ''}
                              style={{
                                width: '100%',
                                maxWidth: 32,
                                height: `${pct}%`,
                                borderRadius: '9999px',
                                backgroundColor: isOff ? undefined : totalMins >= 480 ? 'var(--av-aubergine)' : 'var(--av-coral)',
                              }}
                            />
                            <span className="mt-2 text-muted" style={{ fontSize: '0.72rem', fontWeight: isOff ? 500 : 700 }}>
                              {d.short}
                            </span>
                          </div>
                        );
                      })}
                    </div>
                  </div>
                </div>

                <div className="col-lg-4">
                  <div className="av-card p-4 h-100 d-flex flex-column">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        Incoming Requests
                      </h2>
                      <Link to="/provider/requests" className="small text-decoration-none fw-semibold" style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}>
                        View all
                      </Link>
                    </div>

                    {inbox.length === 0 ? (
                      <p className="small text-muted my-auto text-center py-3">No incoming requests right now.</p>
                    ) : (
                      <div className="d-flex flex-column gap-3 my-auto">
                        {inbox.slice(0, 3).map((r) => {
                          const rid = r.requestId || r.id;
                          return (
                            <div key={rid} className="pb-2 border-bottom" style={{ borderColor: 'var(--av-border)' }}>
                              <div className="d-flex justify-content-between align-items-start gap-2">
                                <div className="min-w-0">
                                  <div className="fw-semibold small text-dark text-truncate">{r.description}</div>
                                  <div className="text-muted text-truncate" style={{ fontSize: '0.74rem' }}>
                                    {r.locationLabel || 'Customer request'}
                                  </div>
                                </div>
                                <span className="av-tag av-tag-amber flex-shrink-0" style={{ fontSize: '0.68rem' }}>
                                  {r.status}
                                </span>
                              </div>
                              {r.status === 'Open' && (
                                <button
                                  type="button"
                                  onClick={() => setOfferReqId(rid)}
                                  className="btn btn-link p-0 small fw-semibold text-decoration-none mt-1"
                                  style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}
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

                <div className="col-lg-3">
                  <div className="av-card-wavy p-4 h-100 d-flex flex-column justify-content-between">
                    <div>
                      <div className="small fw-semibold mb-1" style={{ color: '#A7E8BE', fontSize: '0.72rem' }}>
                        Profile Status
                      </div>
                      <h2 className="h5 fw-bold mb-2 text-white">
                        {profile?.profileStatus || 'Active'}
                      </h2>
                      <p className="small mb-0" style={{ color: 'rgba(255,255,255,0.8)', fontSize: '0.78rem', lineHeight: 1.5 }}>
                        Keep your listings and availability updated to rank higher in search.
                      </p>
                    </div>
                    {user?.id && (
                      <Link
                        to={`/providers/${user.id}`}
                        className="av-btn av-btn-white av-btn-press btn-sm w-100 justify-content-center mt-3"
                      >
                        View public profile
                      </Link>
                    )}
                  </div>
                </div>
              </div>
            </>
          )}

          {initialTab === 'requests' && (
            <>
              <div className="row g-3 mb-4">
                <div className="col-6 col-md-4">
                  <div className="av-card-gradient p-3 h-100">
                    <div className="small opacity-75 mb-1">Open Leads</div>
                    <div className="h3 fw-bold mb-0 text-white">
                      {inbox.filter((r) => r.status === 'Open').length}
                    </div>
                  </div>
                </div>
                <div className="col-6 col-md-4">
                  <div className="av-card p-3 h-100">
                    <div className="small text-muted mb-1">Negotiating</div>
                    <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-aubergine)' }}>
                      {inbox.filter((r) => r.status === 'Negotiating').length}
                    </div>
                  </div>
                </div>
                <div className="col-12 col-md-4">
                  <div className="av-card p-3 h-100">
                    <div className="small text-muted mb-1">Total Inbox</div>
                    <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                      {inbox.length}
                    </div>
                  </div>
                </div>
              </div>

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
                            {(r.status === 'Negotiating' || r.activeOfferId) && (
                              <button
                                type="button"
                                onClick={() => handleOpenNegotiation(rid)}
                                className="av-btn av-btn-aubergine av-btn-press btn-sm"
                              >
                                Review &amp; negotiate offer
                              </button>
                            )}
                            {r.conversationId && r.conversationStatus !== 'Cleared' && (
                              <Link
                                to={`/provider/messages/${r.conversationId}`}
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
            </>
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
                  <button type="submit" disabled={offerSubmitting} className="av-btn av-btn-coral av-btn-press btn-sm">
                    {offerSubmitting ? 'Sending...' : 'Send offer'}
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

          {negotiationDetail && (
            <div className="av-card p-4 mb-4">
              <div className="d-flex justify-content-between align-items-center mb-3">
                <h2 className="h6 fw-bold mb-0">
                  Offer negotiation · Request #{negotiationDetail.request?.requestId}
                </h2>
                <button
                  type="button"
                  onClick={() => setNegotiationDetail(null)}
                  className="av-btn av-btn-ghost btn-sm"
                >
                  Close
                </button>
              </div>
              <div className="d-flex flex-column gap-2">
                {(negotiationDetail.offers || []).map((o) => {
                  const oid = o.offerId || o.id;
                  const isMine = o.offeredByUserId === user?.id;
                  return (
                    <div key={oid} className="p-3 rounded-3 border" style={{ borderColor: 'var(--av-border)' }}>
                      <div className="d-flex flex-wrap justify-content-between align-items-center gap-2">
                        <div>
                          <div className="fw-bold small">
                            {formatPkr(o.priceAmount)} · {o.offeredByName || (isMine ? 'You' : 'Customer')}
                          </div>
                          <div className="small text-muted">
                            {formatDateTimePkt(o.proposedStartUtc)} · {o.scopeDescription}
                          </div>
                        </div>
                        <span className="av-tag av-tag-amber">{o.status}</span>
                      </div>
                      {o.status === 'Pending' && (
                        <div className="d-flex flex-wrap gap-2 mt-2">
                          {isMine ? (
                            <button
                              type="button"
                              onClick={() => handleOfferAction(oid, 'withdraw')}
                              className="av-btn av-btn-outline btn-sm"
                            >
                              Withdraw offer
                            </button>
                          ) : (
                            <>
                              <button
                                type="button"
                                onClick={() => handleOfferAction(oid, 'accept')}
                                className="av-btn av-btn-aubergine btn-sm"
                              >
                                Accept
                              </button>
                              <button
                                type="button"
                                onClick={() => {
                                  setCounterOfferId(oid);
                                  setCounterPrice(String(o.priceAmount || ''));
                                  setCounterNotes(o.scopeDescription || '');
                                }}
                                className="av-btn av-btn-outline btn-sm"
                              >
                                Counter
                              </button>
                              <button
                                type="button"
                                onClick={() => handleOfferAction(oid, 'reject')}
                                className="av-btn av-btn-outline btn-sm text-danger"
                              >
                                Reject
                              </button>
                            </>
                          )}
                        </div>
                      )}
                      {counterOfferId === oid && (
                        <form
                          onSubmit={(e) => {
                            e.preventDefault();
                            handleOfferAction(oid, 'counter');
                          }}
                          className="row g-2 mt-2 align-items-end"
                        >
                          <div className="col-md-4">
                            <input
                              type="number"
                              min="1"
                              required
                              className="av-input av-input-rounded"
                              placeholder="Counter price (PKR)"
                              value={counterPrice}
                              onChange={(e) => setCounterPrice(e.target.value)}
                            />
                          </div>
                          <div className="col-md-5">
                            <input
                              type="text"
                              className="av-input av-input-rounded"
                              placeholder="Scope notes"
                              value={counterNotes}
                              onChange={(e) => setCounterNotes(e.target.value)}
                            />
                          </div>
                          <div className="col-md-3 d-flex gap-2">
                            <button type="submit" className="av-btn av-btn-coral btn-sm">
                              Send counter
                            </button>
                            <button
                              type="button"
                              onClick={() => setCounterOfferId(null)}
                              className="av-btn av-btn-ghost btn-sm"
                            >
                              Cancel
                            </button>
                          </div>
                        </form>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}

          <div className="row g-3">
            <div className={initialTab === 'overview' ? 'col-lg-8' : 'col-12'}>
              <div className="av-card p-4 h-100">
                <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
                  <h2 className="h6 fw-bold mb-0">
                    {initialTab === 'jobs' ? 'All provider jobs' : 'Upcoming & active jobs'}
                  </h2>
                  <div className="d-flex gap-1">
                    {[
                      { key: 'all', label: `All (${jobs.length})` },
                      { key: 'active', label: `Active (${activeJobs.length})` },
                      { key: 'completed', label: `Completed (${completedJobs.length})` },
                    ].map((tab) => (
                      <button
                        key={tab.key}
                        type="button"
                        onClick={() => setJobFilter(tab.key)}
                        className={`av-tag border py-1 ${
                          jobFilter === tab.key ? 'av-tag-aubergine' : 'bg-white text-dark'
                        }`}
                        style={{ cursor: 'pointer', fontSize: '0.74rem' }}
                      >
                        {tab.label}
                      </button>
                    ))}
                  </div>
                </div>

                {visibleJobs.length === 0 ? (
                  <p className="small text-muted mb-0">No jobs scheduled in this view.</p>
                ) : (
                  <div className="d-flex flex-column gap-2" style={{ maxHeight: 360, overflowY: 'auto' }}>
                    {visibleJobs.map((j) => {
                      const jid = j.jobId || j.id;
                      return (
                        <div
                          key={jid}
                          className="d-flex flex-wrap align-items-center justify-content-between gap-3 p-3 rounded-3 border"
                          style={{ borderColor: 'var(--av-border)' }}
                        >
                          <div className="d-flex align-items-center gap-3 min-w-0">
                            <div className="av-avatar flex-shrink-0" style={{ width: 38, height: 38, fontSize: '0.8rem' }}>
                              {getInitials(j.customerName || 'CU')}
                            </div>
                            <div className="min-w-0">
                              <div className="fw-bold small text-dark">
                                {j.categoryName || 'Job'} &middot; {formatDateTimePkt(j.agreedStartUtc || j.scheduledStartUtc)}
                              </div>
                              <div className="small text-muted">
                                {j.customerName} &middot; <strong className="text-dark">{formatPkr(j.agreedPrice)}</strong>
                              </div>
                            </div>
                          </div>
                          <div className="d-flex align-items-center gap-2 flex-wrap">
                            <span
                              className={`av-tag ${
                                j.status === 'Completed'
                                  ? 'av-tag-success'
                                  : j.status === 'InProgress'
                                    ? 'av-tag-amber'
                                    : 'av-tag-aubergine'
                              }`}
                            >
                              {j.status}
                            </span>
                            {j.conversationId && j.conversationStatus !== 'Cleared' && (
                              <Link
                                to={`/provider/messages/${j.conversationId}`}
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
                                {directionsLoadingId === jid ? 'Routing...' : 'Directions'}
                              </button>
                            )}
                            {j.status === 'Accepted' && (
                              <button
                                type="button"
                                disabled={busyJobId === jid}
                                onClick={() => handleJobAction(jid, 'start')}
                                className="av-btn av-btn-aubergine btn-sm py-1 px-2"
                                style={{ fontSize: '0.78rem' }}
                              >
                                {busyJobId === jid ? 'Working...' : 'Start'}
                              </button>
                            )}
                            {j.status === 'InProgress' && (
                              <button
                                type="button"
                                disabled={busyJobId === jid}
                                onClick={() => handleJobAction(jid, 'complete')}
                                className="av-btn av-btn-coral btn-sm py-1 px-2"
                                style={{ fontSize: '0.78rem' }}
                              >
                                {busyJobId === jid ? 'Working...' : 'Complete'}
                              </button>
                            )}
                            {(j.status === 'Accepted' || j.status === 'InProgress') && (
                              <button
                                type="button"
                                disabled={busyJobId === jid}
                                onClick={() => {
                                  setCancelJobId(jid);
                                  setCancelReason('');
                                }}
                                className="av-btn av-btn-outline btn-sm py-1 px-2 text-danger"
                                style={{ fontSize: '0.78rem' }}
                              >
                                Cancel
                              </button>
                            )}
                          </div>
                          {cancelJobId === jid && (
                            <form
                              onSubmit={(e) => {
                                e.preventDefault();
                                handleJobAction(jid, 'cancel', cancelReason);
                              }}
                              className="w-100 d-flex flex-wrap gap-2 mt-2 pt-2 border-top"
                            >
                              <input
                                type="text"
                                required
                                className="av-input av-input-rounded flex-grow-1"
                                placeholder="Reason for cancelling job..."
                                value={cancelReason}
                                onChange={(e) => setCancelReason(e.target.value)}
                              />
                              <button type="submit" disabled={busyJobId === jid} className="av-btn av-btn-coral btn-sm">
                                Confirm cancel
                              </button>
                              <button
                                type="button"
                                onClick={() => setCancelJobId(null)}
                                className="av-btn av-btn-ghost btn-sm"
                              >
                                Dismiss
                              </button>
                            </form>
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            </div>

            {initialTab === 'overview' && (
              <div className="col-lg-4">
                <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                  <h2 className="h6 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                    Job Completion
                  </h2>
                  <div className="d-flex flex-column align-items-center my-auto py-2">
                    <svg width="190" height="108" viewBox="0 0 180 102" aria-label={`${completionPct}% jobs completed`}>
                      <defs>
                        <pattern id="av-prov-stripe" width="6" height="6" patternTransform="rotate(45 0 0)" patternUnits="userSpaceOnUse">
                          <rect width="6" height="6" fill="#F4F8F6" />
                          <line x1="0" y1="0" x2="0" y2="6" stroke="#C9D9D2" strokeWidth="2.5" />
                        </pattern>
                      </defs>
                      <path
                        d="M 20 90 A 70 70 0 0 1 160 90"
                        fill="none"
                        stroke="url(#av-prov-stripe)"
                        strokeWidth="18"
                        strokeLinecap="round"
                      />
                      {activeArc > 0 && (
                        <path
                          d="M 20 90 A 70 70 0 0 1 160 90"
                          fill="none"
                          stroke="#5BBB7B"
                          strokeWidth="18"
                          strokeLinecap="round"
                          strokeDasharray={`${completedArc + activeArc} ${arcLen}`}
                        />
                      )}
                      {completedArc > 0 && (
                        <path
                          d="M 20 90 A 70 70 0 0 1 160 90"
                          fill="none"
                          stroke="#1F4B3F"
                          strokeWidth="18"
                          strokeLinecap="round"
                          strokeDasharray={`${completedArc} ${arcLen}`}
                        />
                      )}
                      <text x="90" y="74" textAnchor="middle" fontSize="26" fontWeight="800" fill="#1A2421">
                        {completionPct}%
                      </text>
                      <text x="90" y="92" textAnchor="middle" fontSize="10" fontWeight="600" fill="#62706B">
                        Jobs Completed
                      </text>
                    </svg>
                  </div>
                  <div className="d-flex justify-content-center gap-3 small" style={{ fontSize: '0.73rem' }}>
                    <span className="d-inline-flex align-items-center gap-1 text-muted">
                      <span className="rounded-circle d-inline-block" style={{ width: 8, height: 8, backgroundColor: '#1F4B3F' }} />
                      Done ({completedCount})
                    </span>
                    <span className="d-inline-flex align-items-center gap-1 text-muted">
                      <span className="rounded-circle d-inline-block" style={{ width: 8, height: 8, backgroundColor: '#5BBB7B' }} />
                      Active ({activeCount})
                    </span>
                    <span className="d-inline-flex align-items-center gap-1 text-muted">
                      <span className="rounded-circle d-inline-block" style={{ width: 8, height: 8, backgroundColor: '#C9D9D2' }} />
                      Open ({openReqCount})
                    </span>
                  </div>
                </div>
              </div>
            )}
          </div>

          {directionsData && (
            <LiveNavigationPanel
              initialRoute={directionsData}
              onRouteUpdated={(updated) => setDirectionsData(updated)}
              onClose={() => setDirectionsData(null)}
            />
          )}
        </>
      )}
    </div>
  );
}
