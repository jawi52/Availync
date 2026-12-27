import { useCallback, useEffect, useMemo, useState } from 'react';
import { createPortal } from 'react-dom';
import { Link } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { defaultNextWeekdayWindowUtc, formatDateTimePkt, formatPkr, getInitials } from '../utils/formatters.js';

const MONTH_SHORT = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

function ArrowUpRightIcon({ size = 14 }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <line x1="7" y1="17" x2="17" y2="7" />
      <polyline points="7 7 17 7 17 17" />
    </svg>
  );
}

function inspectionStatusTagClass(status) {
  if (status === 'Completed' || status === 'Accepted') return 'av-tag-success';
  if (status === 'InProgress' || status === 'Pending') return 'av-tag-amber';
  if (status === 'Cancelled' || status === 'Rejected') return 'av-tag-danger';
  return 'av-tag-aubergine';
}

export default function CustomerDashboardPage({ initialTab = 'overview' }) {
  const { user } = useAuth();
  const [summary, setSummary] = useState(null);
  const [requests, setRequests] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [inspections, setInspections] = useState([]);
  const [selectedRequest, setSelectedRequest] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [actionError, setActionError] = useState(null);
  const [actionSuccess, setActionSuccess] = useState('');

  const [counterOfferId, setCounterOfferId] = useState(null);
  const [counterAmount, setCounterAmount] = useState('');

  const [cancelInspId, setCancelInspId] = useState(null);
  const [cancelInspReason, setCancelInspReason] = useState('');
  const [busyInspId, setBusyInspId] = useState(null);

  const [reviewJobId, setReviewJobId] = useState(null);
  const [reviewRating, setReviewRating] = useState(5);
  const [reviewComment, setReviewComment] = useState('');
  const [reviewDoneMsg, setReviewDoneMsg] = useState(null);
  const [reviewError, setReviewError] = useState(null);
  const [reviewSubmitting, setReviewSubmitting] = useState(false);

  const [jobFilter, setJobFilter] = useState(initialTab === 'jobs' ? 'all' : 'all');
  const [hoveredMonthIdx, setHoveredMonthIdx] = useState(null);

  const currentUserId = user?.id != null ? Number(user.id) : null;

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    setSummary(null);
    setRequests([]);
    setJobs([]);
    setInspections([]);
    setSelectedRequest(null);
    try {
      const [dash, reqs, jobList, inspList] = await Promise.all([
        marketplaceApi.getCustomerDashboard(),
        marketplaceApi.getMyRequests(1, 100),
        marketplaceApi.getMyJobs(1, 100, '', 'customer'),
        marketplaceApi.getMyInspections(1, 100, '', 'customer'),
      ]);
      setSummary(dash);
      const reqItems = reqs?.items || [];
      setRequests(reqItems);
      const rawJobs = jobList?.items || [];
      const customerOnlyJobs =
        currentUserId == null
          ? rawJobs
          : rawJobs.filter((j) => Number(j.customerUserId) === currentUserId);
      setJobs(customerOnlyJobs);

      const rawInsp = inspList?.items || [];
      const customerOnlyInsp =
        currentUserId == null
          ? rawInsp
          : rawInsp.filter((si) => Number(si.customerUserId) === currentUserId);
      setInspections(customerOnlyInsp);

      if (reqItems.length > 0) {
        const firstId = reqItems[0].requestId || reqItems[0].id;
        if (firstId) {
          const detail = await marketplaceApi.getRequestDetail(firstId).catch(() => null);
          setSelectedRequest(detail);
        }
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

  const handleSelectRequest = async (reqId) => {
    setActionError(null);
    try {
      const detail = await marketplaceApi.getRequestDetail(reqId);
      setSelectedRequest(detail);
    } catch (err) {
      setActionError(err);
    }
  };

  const handleOfferAction = async (offerId, action) => {
    setActionError(null);
    try {
      if (action === 'accept') await marketplaceApi.acceptOffer(offerId);
      else if (action === 'reject') await marketplaceApi.rejectOffer(offerId);
      else if (action === 'withdraw') await marketplaceApi.withdrawOffer(offerId);
      else if (action === 'counter') {
        const targetOffer = offers.find((o) => (o.offerId || o.id) === offerId);
        const ensureUtcIso = (val, fallback) => {
          if (!val) return fallback;
          const s = String(val);
          return /[Z+-]\d{0,2}:?\d{0,2}$/.test(s) ? s : `${s}Z`;
        };
        const fallbackWin = defaultNextWeekdayWindowUtc();
        const startUtc = ensureUtcIso(targetOffer?.proposedStartUtc, fallbackWin.start);
        const endUtc = ensureUtcIso(targetOffer?.proposedEndUtc, fallbackWin.end);
        await marketplaceApi.counterOffer(offerId, {
          priceAmount: Number(counterAmount),
          proposedStartUtc: startUtc,
          proposedEndUtc: endUtc,
          scopeDescription: targetOffer?.scopeDescription || 'Customer counteroffer',
        });
        setCounterOfferId(null);
        setCounterAmount('');
      }
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleCancelRequest = async (reqId) => {
    setActionError(null);
    try {
      await marketplaceApi.cancelRequest(reqId);
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleCancelJob = async (jobId) => {
    setActionError(null);
    setActionSuccess('');
    try {
      await marketplaceApi.cancelJob(jobId, 'Cancelled by customer');
      setActionSuccess(`Job #${jobId} cancelled.`);
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleInspectionAction = async (inspectionId, action, reasonText = '') => {
    setActionError(null);
    setActionSuccess('');
    setBusyInspId(inspectionId);
    try {
      if (action === 'accept') {
        await marketplaceApi.acceptInspection(inspectionId);
        setActionSuccess(`Inspection #${inspectionId} accepted.`);
      } else if (action === 'reject') {
        await marketplaceApi.rejectInspection(inspectionId);
        setActionSuccess(`Inspection #${inspectionId} rejected.`);
      } else if (action === 'cancel') {
        await marketplaceApi.cancelInspection(inspectionId, reasonText.trim() || 'Cancelled by customer');
        setCancelInspId(null);
        setCancelInspReason('');
        setActionSuccess(`Inspection #${inspectionId} cancelled.`);
      }
      await loadData();
    } catch (err) {
      setActionError(err);
    } finally {
      setBusyInspId(null);
    }
  };

  const openReviewModal = (jobId) => {
    setReviewError(null);
    setReviewDoneMsg(null);
    setReviewRating(5);
    setReviewComment('');
    setReviewJobId(jobId);
  };

  const closeReviewModal = () => {
    setReviewError(null);
    setReviewJobId(null);
  };

  useEffect(() => {
    if (!reviewJobId) return undefined;
    const prevOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const onKeyDown = (e) => {
      if (e.key === 'Escape' && !reviewSubmitting) {
        setReviewError(null);
        setReviewJobId(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      document.body.style.overflow = prevOverflow;
    };
  }, [reviewJobId, reviewSubmitting]);

  const handleSubmitReview = async (e) => {
    e.preventDefault();
    if (!reviewJobId || reviewSubmitting) return;
    setReviewError(null);
    setReviewDoneMsg(null);
    setReviewSubmitting(true);
    try {
      await marketplaceApi.submitReview(reviewJobId, Number(reviewRating), reviewComment.trim() || null);
      setReviewDoneMsg('Review submitted! Thank you for your feedback.');
      setReviewJobId(null);
      setReviewComment('');
      await loadData();
      if (typeof window !== 'undefined' && typeof window.scrollTo === 'function') {
        window.scrollTo({ top: 0, behavior: 'smooth' });
      }
      if (typeof document !== 'undefined' && document.documentElement) {
        document.documentElement.scrollTop = 0;
      }
    } catch (err) {
      setReviewError(err);
    } finally {
      setReviewSubmitting(false);
    }
  };

  const completedJobs = useMemo(() => jobs.filter((j) => j.status === 'Completed'), [jobs]);
  const unreviewedCompletedJobs = useMemo(() => completedJobs.filter((j) => !j.hasReview), [completedJobs]);
  const activeOrUpcomingJobs = useMemo(
    () => jobs.filter((j) => j.status === 'Accepted' || j.status === 'InProgress'),
    [jobs]
  );
  const offers = selectedRequest?.offers || [];

  const completedInspections = useMemo(() => inspections.filter((si) => si.status === 'Completed'), [inspections]);
  const activeInspections = useMemo(
    () => inspections.filter((si) => si.status === 'Pending' || si.status === 'Accepted' || si.status === 'InProgress'),
    [inspections]
  );

  const completedJobSpend = useMemo(
    () =>
      summary && typeof summary.completedJobSpendPkr === 'number'
        ? summary.completedJobSpendPkr
        : completedJobs.reduce((acc, j) => acc + (Number(j.agreedPrice) || 0), 0),
    [summary, completedJobs]
  );
  const completedInspectionSpend = useMemo(
    () =>
      summary && typeof summary.completedInspectionSpendPkr === 'number'
        ? summary.completedInspectionSpendPkr
        : completedInspections.reduce((acc, si) => acc + (Number(si.feeAmount) || 0), 0),
    [summary, completedInspections]
  );
  const totalSpent = useMemo(
    () =>
      summary && typeof summary.totalSpentPkr === 'number'
        ? summary.totalSpentPkr
        : completedJobSpend + completedInspectionSpend,
    [summary, completedJobSpend, completedInspectionSpend]
  );

  const totalInspectionsCount = summary?.totalInspections ?? inspections.length;
  const completedInspCount = summary?.completedInspections ?? completedInspections.length;
  const activeInspCount = activeInspections.length;

  // 8-month pill bar series (clean Donezo proportions)
  const monthlySeries = useMemo(() => {
    const now = new Date();
    const buckets = [];
    for (let i = 7; i >= 0; i -= 1) {
      const d = new Date(now.getFullYear(), now.getMonth() - i, 1);
      buckets.push({
        key: `${d.getFullYear()}-${d.getMonth()}`,
        label: MONTH_SHORT[d.getMonth()],
        year: d.getFullYear(),
        spent: 0,
        count: 0,
      });
    }
    const bucketMap = new Map(buckets.map((b) => [b.key, b]));

    completedJobs.forEach((j) => {
      const rawDate = j.completedAtUtc || j.agreedStartUtc || j.scheduledStartUtc || j.createdAtUtc;
      if (!rawDate) return;
      const dt = new Date(rawDate);
      if (Number.isNaN(dt.getTime())) return;
      const key = `${dt.getFullYear()}-${dt.getMonth()}`;
      const bucket = bucketMap.get(key);
      if (bucket) {
        bucket.spent += Number(j.agreedPrice) || 0;
        bucket.count += 1;
      }
    });

    return buckets;
  }, [completedJobs]);

  const maxMonthlySpend = useMemo(
    () => Math.max(1, ...monthlySeries.map((m) => m.spent)),
    [monthlySeries]
  );

  // Top spending categories
  const categoryBreakdown = useMemo(() => {
    const map = new Map();
    completedJobs.forEach((j) => {
      const cat = j.categoryName || 'General Service';
      const cur = map.get(cat) || { name: cat, spent: 0, count: 0 };
      cur.spent += Number(j.agreedPrice) || 0;
      cur.count += 1;
      map.set(cat, cur);
    });
    return Array.from(map.values())
      .sort((a, b) => b.spent - a.spent)
      .slice(0, 5);
  }, [completedJobs]);

  // Semi-circular completion gauge metrics
  const openCount = (summary?.openRequests ?? 0) + (summary?.negotiatingRequests ?? 0);
  const activeCount = (summary?.acceptedJobs ?? 0) + (summary?.inProgressJobs ?? 0);
  const completedCount = summary?.completedJobs ?? completedJobs.length;
  const totalPipeline = Math.max(1, completedCount + activeCount + openCount);
  const completionPct = Math.round((completedCount / totalPipeline) * 100);
  const inProgressPct = Math.round((activeCount / totalPipeline) * 100);

  // Semi-circle arc math (radius 70, circumference of half-circle = pi * 70 ≈ 219.91)
  const arcLen = 219.91;
  const completedArc = (completionPct / 100) * arcLen;
  const inProgressArc = (inProgressPct / 100) * arcLen;

  const visibleJobs = useMemo(() => {
    if (jobFilter === 'completed') return completedJobs;
    if (jobFilter === 'active') return activeOrUpcomingJobs;
    return jobs;
  }, [jobFilter, jobs, completedJobs, activeOrUpcomingJobs]);

  const nextJob = activeOrUpcomingJobs[0] || null;

  const renderInspectionsSection = () => (
    <div className="av-card p-4 mb-4">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
        <div>
          <h2 className="h6 fw-bold mb-0">My Inspections</h2>
          <p className="small text-muted mb-0" style={{ fontSize: '0.76rem' }}>
            Paid inspection visits requested by providers before sending a final quotation.
          </p>
        </div>
        <span className="av-tag av-tag-cream" style={{ fontSize: '0.72rem' }}>
          {inspections.length} total
        </span>
      </div>

      {inspections.length === 0 ? (
        <p className="small text-muted mb-0">No inspections yet.</p>
      ) : (
        <div className="d-flex flex-column gap-2" style={{ maxHeight: 380, overflowY: 'auto' }}>
          {inspections.map((si) => {
            const sid = si.inspectionId;
            const canCancel = si.status === 'Pending' || si.status === 'Accepted';
            return (
              <div
                key={sid}
                className="d-flex flex-wrap align-items-start justify-content-between gap-3 p-3 rounded-3 border"
                style={{ borderColor: 'var(--av-border)' }}
              >
                <div className="d-flex align-items-start gap-3 min-w-0">
                  <div className="av-avatar flex-shrink-0" style={{ width: 38, height: 38, fontSize: '0.8rem' }}>
                    {getInitials(si.providerName || 'PR')}
                  </div>
                  <div className="min-w-0">
                    <div className="fw-bold small text-dark">
                      Inspection #{sid} &middot; Request #{si.requestId} &middot; {si.categoryName}
                    </div>
                    <div className="small text-muted">
                      {si.providerName} &middot; <strong className="text-dark">{formatPkr(si.feeAmount)}</strong> &middot; {formatDateTimePkt(si.proposedStartUtc)}
                    </div>
                    <div className="small text-muted mt-1" style={{ wordBreak: 'break-word' }}>
                      {si.scopeDescription}
                    </div>
                  </div>
                </div>

                <div className="d-flex align-items-center gap-2 flex-wrap">
                  <span className={`av-tag ${inspectionStatusTagClass(si.status)}`}>
                    {si.status}
                  </span>
                  {si.conversationId && si.conversationStatus !== 'Cleared' && (
                    <Link
                      to={`/customer/messages/${si.conversationId}`}
                      className="av-btn av-btn-outline py-1 px-2"
                      style={{ fontSize: '0.78rem' }}
                    >
                      Message
                    </Link>
                  )}
                  {si.status === 'Pending' && (
                    <>
                      <button
                        type="button"
                        disabled={busyInspId === sid}
                        onClick={() => handleInspectionAction(sid, 'accept')}
                        className="av-btn av-btn-aubergine av-btn-press btn-sm py-1 px-2"
                        style={{ fontSize: '0.78rem' }}
                      >
                        Accept
                      </button>
                      <button
                        type="button"
                        disabled={busyInspId === sid}
                        onClick={() => handleInspectionAction(sid, 'reject')}
                        className="av-btn av-btn-ghost btn-sm py-1 px-2 text-danger"
                        style={{ fontSize: '0.78rem' }}
                      >
                        Reject
                      </button>
                    </>
                  )}
                  {canCancel && (
                    <button
                      type="button"
                      disabled={busyInspId === sid}
                      onClick={() => {
                        setCancelInspId(sid);
                        setCancelInspReason('');
                      }}
                      className="av-btn av-btn-outline btn-sm py-1 px-2 text-danger"
                      style={{ fontSize: '0.78rem' }}
                    >
                      Cancel
                    </button>
                  )}
                  {si.status === 'InProgress' && (
                    <span className="small text-muted" style={{ fontSize: '0.74rem' }}>
                      Inspection started — cannot be cancelled
                    </span>
                  )}
                  {si.status === 'Completed' && (
                    <span className="small text-muted" style={{ fontSize: '0.74rem' }}>
                      {si.hasLiveFinalOffer ? 'Final job offer sent' : 'Completed — awaiting final job offer'}
                    </span>
                  )}
                </div>

                {cancelInspId === sid && (
                  <form
                    onSubmit={(e) => {
                      e.preventDefault();
                      handleInspectionAction(sid, 'cancel', cancelInspReason);
                    }}
                    className="w-100 d-flex flex-wrap gap-2 mt-2 pt-2 border-top"
                  >
                    <input
                      type="text"
                      required
                      maxLength={300}
                      className="av-input av-input-rounded flex-grow-1"
                      placeholder="Reason for cancelling inspection..."
                      value={cancelInspReason}
                      onChange={(e) => setCancelInspReason(e.target.value)}
                    />
                    <button type="submit" disabled={busyInspId === sid} className="av-btn av-btn-coral btn-sm">
                      Confirm cancel
                    </button>
                    <button
                      type="button"
                      onClick={() => setCancelInspId(null)}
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
  );

  return (
    <div className="av-page-enter">
      {/* Header */}
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            {initialTab === 'requests' ? 'My requests' : initialTab === 'jobs' ? 'My jobs' : 'Dashboard'}
          </h1>
          <p className="text-muted small mb-0">
            Plan, track, and manage your local service requests and spending with ease.
          </p>
        </div>
        <div className="d-flex flex-wrap gap-2">
          <Link to="/request/new" className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">
            + New Request
          </Link>
          <Link to="/search" className="av-btn av-btn-outline av-btn-press btn-sm px-3">
            Find Providers
          </Link>
        </div>
      </div>

      {loading && <LoadingState message="Loading customer dashboard..." />}
      <ErrorBanner error={error} onRetry={loadData} />
      <ErrorBanner error={actionError} />
      {actionSuccess && (
        <div className="alert alert-success py-2 small" role="status">
          {actionSuccess}
        </div>
      )}
      {reviewDoneMsg && (
        <div
          className="alert alert-success py-2 small d-flex align-items-center justify-content-between gap-2"
          role="status"
          data-testid="review-confirmation-banner"
        >
          <span>{reviewDoneMsg}</span>
          <button
            type="button"
            className="btn-close btn-sm"
            aria-label="Dismiss confirmation"
            onClick={() => setReviewDoneMsg(null)}
          />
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
                        Total Spent
                      </span>
                      <Link
                        to="/customer/jobs"
                        className="av-kpi-arrow bg-white text-decoration-none"
                        style={{ color: 'var(--av-aubergine)' }}
                        aria-label="View jobs"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="fw-bold mb-2 text-white text-nowrap" style={{ fontSize: 'clamp(1.25rem, 1.9vw, 1.7rem)', lineHeight: 1.15 }}>
                      {formatPkr(totalSpent)}
                    </div>
                    <div className="small" style={{ fontSize: '0.73rem', color: 'rgba(255,255,255,0.88)', lineHeight: 1.35 }}>
                      Jobs: {formatPkr(completedJobSpend)} &middot; Inspections: {formatPkr(completedInspectionSpend)}
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Completed Jobs</span>
                      <Link
                        to="/customer/jobs"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View completed jobs"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {completedCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      {activeCount} active right now
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Inspections</span>
                      <Link
                        to="/customer/jobs"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View inspections"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-aubergine)' }}>
                      {totalInspectionsCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      {completedInspCount} completed &middot; {activeInspCount} active
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Open Requests</span>
                      <Link
                        to="/customer/requests"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View open requests"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {openCount}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      {summary?.totalRequests ?? requests.length} total all-time
                    </div>
                  </div>
                </div>
              </div>

              {/* Row 2: Donezo Middle Row — Pill Analytics (5) + Next Up Reminder (3) + Top Categories (4) */}
              <div className="row g-3 mb-4">
                <div className="col-lg-5">
                  <div className="av-card p-4 h-100 d-flex flex-column">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-2">
                      <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        Spending Analytics
                      </h2>
                      <span className="small text-muted" style={{ fontSize: '0.75rem' }}>
                        {hoveredMonthIdx != null
                          ? `${monthlySeries[hoveredMonthIdx].label}: ${formatPkr(monthlySeries[hoveredMonthIdx].spent)}`
                          : 'Last 8 months'}
                      </span>
                    </div>

                    <div
                      className="d-flex align-items-end justify-content-between gap-2 pt-4 mt-auto"
                      style={{ height: 190 }}
                      role="img"
                      aria-label="Monthly spending pill bar chart"
                    >
                      {monthlySeries.map((m, idx) => {
                        const isZero = m.spent === 0;
                        const pct = isZero ? 58 : Math.max(24, Math.round((m.spent / maxMonthlySpend) * 100));
                        const isPeak = m.spent === maxMonthlySpend && m.spent > 0;
                        const isHovered = hoveredMonthIdx === idx;
                        return (
                          <div
                            key={m.key}
                            className="flex-fill d-flex flex-column align-items-center h-100 justify-content-end"
                            onMouseEnter={() => setHoveredMonthIdx(idx)}
                            onMouseLeave={() => setHoveredMonthIdx(null)}
                            style={{ cursor: 'pointer' }}
                            title={`${m.label} ${m.year}: ${formatPkr(m.spent)} (${m.count} jobs)`}
                          >
                            {isHovered && (
                              <span
                                className="badge rounded-pill mb-1"
                                style={{
                                  backgroundColor: 'var(--av-aubergine)',
                                  color: '#fff',
                                  fontSize: '0.62rem',
                                }}
                              >
                                {m.count}j
                              </span>
                            )}
                            <div
                              className={isZero ? 'av-bar-striped' : ''}
                              style={{
                                width: '100%',
                                maxWidth: 32,
                                height: `${pct}%`,
                                borderRadius: '9999px',
                                backgroundColor: isZero
                                  ? undefined
                                  : isHovered || isPeak
                                    ? 'var(--av-aubergine)'
                                    : 'var(--av-coral)',
                                transition: 'height 240ms var(--av-ease), background-color 150ms ease',
                              }}
                            />
                            <span
                              className="mt-2 text-muted"
                              style={{
                                fontSize: '0.72rem',
                                fontWeight: isHovered ? 700 : 500,
                                color: isHovered ? 'var(--av-dark)' : undefined,
                              }}
                            >
                              {m.label}
                            </span>
                          </div>
                        );
                      })}
                    </div>
                  </div>
                </div>

                <div className="col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div>
                      <h2 className="h6 fw-bold mb-3" style={{ color: 'var(--av-dark)' }}>
                        Next Scheduled
                      </h2>
                      {nextJob ? (
                        <div>
                          <div className="fw-bold mb-1" style={{ fontSize: '1.05rem', color: 'var(--av-dark)', lineHeight: 1.35 }}>
                            {nextJob.categoryName || 'Service Job'}
                          </div>
                          <div className="small text-muted mb-2">
                            with {nextJob.providerName || 'Provider'}
                          </div>
                          <div
                            className="small fw-medium px-2 py-1 rounded-2 d-inline-block"
                            style={{ backgroundColor: 'var(--av-cream-alt)', color: 'var(--av-aubergine)', fontSize: '0.76rem' }}
                          >
                            {formatDateTimePkt(nextJob.agreedStartUtc || nextJob.scheduledStartUtc)}
                          </div>
                        </div>
                      ) : (
                        <p className="small text-muted mb-0">
                          No upcoming jobs scheduled right now. Start a new request anytime.
                        </p>
                      )}
                    </div>

                    <div className="mt-3">
                      {nextJob?.conversationId && nextJob.conversationStatus !== 'Cleared' ? (
                        <Link
                          to={`/customer/messages/${nextJob.conversationId}`}
                          className="av-btn av-btn-aubergine av-btn-press btn-sm w-100 justify-content-center"
                        >
                          Message Provider
                        </Link>
                      ) : (
                        <Link
                          to="/search"
                          className="av-btn av-btn-aubergine av-btn-press btn-sm w-100 justify-content-center"
                        >
                          Browse Pros
                        </Link>
                      )}
                    </div>
                  </div>
                </div>

                <div className="col-lg-4">
                  <div className="av-card p-4 h-100 d-flex flex-column overflow-hidden min-w-0">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <h2 className="h6 fw-bold mb-0 min-w-0 text-truncate" style={{ color: 'var(--av-dark)' }}>
                        Top Categories
                      </h2>
                      <Link
                        to="/request/new"
                        className="av-btn av-btn-outline btn-sm py-0 px-2 text-decoration-none flex-shrink-0"
                        style={{ fontSize: '0.74rem' }}
                      >
                        + New
                      </Link>
                    </div>

                    {categoryBreakdown.length === 0 ? (
                      <div className="small text-muted my-auto text-center py-3">
                        Complete a job to see category spending.
                      </div>
                    ) : (
                      <div className="d-flex flex-column gap-3 my-auto min-w-0">
                        {categoryBreakdown.map((cat) => (
                          <div key={cat.name} className="d-flex align-items-start justify-content-between gap-2 min-w-0">
                            <div className="d-flex align-items-center gap-2 flex-grow-1 min-w-0">
                              <span
                                className="rounded-3 d-inline-flex align-items-center justify-content-center flex-shrink-0 fw-bold"
                                style={{
                                  width: 32,
                                  height: 32,
                                  backgroundColor: 'var(--av-aubergine-soft)',
                                  color: 'var(--av-aubergine)',
                                  fontSize: '0.78rem',
                                }}
                              >
                                {cat.name.slice(0, 2).toUpperCase()}
                              </span>
                              <div className="min-w-0 flex-grow-1">
                                <div className="small fw-semibold text-dark av-wrap-anywhere" title={cat.name}>
                                  {cat.name}
                                </div>
                                <div className="text-muted text-nowrap" style={{ fontSize: '0.72rem' }}>
                                  {cat.count} {cat.count === 1 ? 'job' : 'jobs'}
                                </div>
                              </div>
                            </div>
                            <span className="small fw-bold text-nowrap flex-shrink-0 text-end" style={{ color: 'var(--av-aubergine)' }}>
                              {formatPkr(cat.spent)}
                            </span>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                </div>
              </div>

              {/* Row 3: Donezo Bottom Row — Job History (5) + Semi-Circle Gauge (4) + Wavy Review Card (3) */}
              <div className="row g-3 mb-4">
                <div className="col-lg-5">
                  <div className="av-card p-4 h-100 d-flex flex-column">
                    <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
                      <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        Recent Jobs
                      </h2>
                      <div className="d-flex gap-1">
                        {[
                          { key: 'all', label: 'All' },
                          { key: 'active', label: 'Active' },
                          { key: 'completed', label: 'Done' },
                        ].map((tab) => (
                          <button
                            key={tab.key}
                            type="button"
                            onClick={() => setJobFilter(tab.key)}
                            className={`av-tag border py-0 px-2 ${
                              jobFilter === tab.key ? 'av-tag-aubergine' : 'bg-white text-dark'
                            }`}
                            style={{ cursor: 'pointer', fontSize: '0.72rem' }}
                          >
                            {tab.label}
                          </button>
                        ))}
                      </div>
                    </div>

                    {visibleJobs.length === 0 ? (
                      <p className="small text-muted my-auto text-center py-3">No jobs in this view.</p>
                    ) : (
                      <div className="d-flex flex-column gap-3 pe-1" style={{ maxHeight: 220, overflowY: 'auto' }}>
                        {visibleJobs.slice(0, 8).map((j) => {
                          const jid = j.jobId || j.id;
                          return (
                            <div key={jid} className="d-flex align-items-center justify-content-between gap-2">
                              <div className="d-flex align-items-center gap-2 min-w-0">
                                <div
                                  className="av-avatar flex-shrink-0"
                                  style={{ width: 34, height: 34, fontSize: '0.75rem' }}
                                >
                                  {getInitials(j.providerName || 'PR')}
                                </div>
                                <div className="min-w-0">
                                  <div className="small fw-semibold text-dark text-truncate">
                                    {j.providerName || 'Provider'}
                                  </div>
                                  <div className="text-muted text-truncate" style={{ fontSize: '0.72rem' }}>
                                    {j.categoryName || 'Service'} · {formatPkr(j.agreedPrice)}
                                  </div>
                                </div>
                              </div>

                              <div className="d-flex align-items-center gap-2 flex-shrink-0">
                                <span
                                  className={`av-tag ${
                                    j.status === 'Completed'
                                      ? 'av-tag-success'
                                      : j.status === 'InProgress'
                                        ? 'av-tag-amber'
                                        : 'av-tag-aubergine'
                                  }`}
                                  style={{ fontSize: '0.68rem' }}
                                >
                                  {j.status}
                                </span>
                                {j.status === 'Accepted' && (
                                  <button
                                    type="button"
                                    onClick={() => handleCancelJob(jid)}
                                    className="btn btn-link btn-sm text-danger text-decoration-none p-0"
                                    style={{ fontSize: '0.72rem' }}
                                  >
                                    Cancel
                                  </button>
                                )}
                                {j.status === 'InProgress' && (
                                  <span className="text-muted" style={{ fontSize: '0.68rem' }}>
                                    In progress — cannot cancel
                                  </span>
                                )}
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </div>

                <div className="col-lg-4">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <h2 className="h6 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      Request Progress
                    </h2>

                    <div className="d-flex flex-column align-items-center my-auto py-2">
                      <svg width="190" height="108" viewBox="0 0 180 102" aria-label={`${completionPct}% requests completed`}>
                        <defs>
                          <pattern id="av-diag-stripe" width="6" height="6" patternTransform="rotate(45 0 0)" patternUnits="userSpaceOnUse">
                            <rect width="6" height="6" fill="#F4F8F6" />
                            <line x1="0" y1="0" x2="0" y2="6" stroke="#C9D9D2" strokeWidth="2.5" />
                          </pattern>
                        </defs>
                        {/* Background striped arc */}
                        <path
                          d="M 20 90 A 70 70 0 0 1 160 90"
                          fill="none"
                          stroke="url(#av-diag-stripe)"
                          strokeWidth="18"
                          strokeLinecap="round"
                        />
                        {/* In Progress arc */}
                        {inProgressArc > 0 && (
                          <path
                            d="M 20 90 A 70 70 0 0 1 160 90"
                            fill="none"
                            stroke="#5BBB7B"
                            strokeWidth="18"
                            strokeLinecap="round"
                            strokeDasharray={`${completedArc + inProgressArc} ${arcLen}`}
                          />
                        )}
                        {/* Completed arc */}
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
                        Completed ({completedCount})
                      </span>
                      <span className="d-inline-flex align-items-center gap-1 text-muted">
                        <span className="rounded-circle d-inline-block" style={{ width: 8, height: 8, backgroundColor: '#5BBB7B' }} />
                        Active ({activeCount})
                      </span>
                      <span className="d-inline-flex align-items-center gap-1 text-muted">
                        <span className="rounded-circle d-inline-block" style={{ width: 8, height: 8, backgroundColor: '#C9D9D2' }} />
                        Open ({openCount})
                      </span>
                    </div>
                  </div>
                </div>

                <div className="col-lg-3">
                  <div className="av-card-wavy p-4 h-100 d-flex flex-column justify-content-between">
                    <div>
                      <div className="small fw-semibold mb-1" style={{ color: '#A7E8BE', fontSize: '0.72rem' }}>
                        Feedback
                      </div>
                      <h2 className="h5 fw-bold mb-2 text-white">Leave a review</h2>
                      <p className="small mb-0" style={{ color: 'rgba(255,255,255,0.8)', fontSize: '0.78rem', lineHeight: 1.5 }}>
                        {completedJobs.length > 0
                          ? `You have ${completedJobs.length} completed ${completedJobs.length === 1 ? 'job' : 'jobs'} eligible for feedback.`
                          : 'Rate your provider once a job is completed.'}
                      </p>
                    </div>

                    <div className="mt-3">
                      {reviewDoneMsg && (
                        <div
                          className="rounded-3 px-2 py-1 small mb-2"
                          style={{ backgroundColor: 'rgba(91, 187, 123, 0.22)', color: '#D7F5E1', fontSize: '0.74rem' }}
                        >
                          {reviewDoneMsg}
                        </div>
                      )}
                      {unreviewedCompletedJobs.length > 0 && (
                        <button
                          type="button"
                          onClick={() => openReviewModal(unreviewedCompletedJobs[0].jobId || unreviewedCompletedJobs[0].id)}
                          className="av-btn av-btn-white av-btn-press btn-sm w-100 justify-content-center"
                        >
                          Write a review
                        </button>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            </>
          )}

          {renderInspectionsSection()}

          {/* Requests & Negotiation Workspace */}
          {(initialTab === 'overview' || initialTab === 'requests') && (
            <>
              {initialTab === 'requests' && (
                <div className="row g-3 mb-4">
                  <div className="col-6 col-md-3">
                    <div className="av-card-gradient p-3 h-100">
                      <div className="small opacity-75 mb-1">Open &amp; Negotiating</div>
                      <div className="h3 fw-bold mb-0 text-white">
                        {requests.filter((r) => r.status === 'Open' || r.status === 'Negotiating').length}
                      </div>
                    </div>
                  </div>
                  <div className="col-6 col-md-3">
                    <div className="av-card p-3 h-100">
                      <div className="small text-muted mb-1">Accepted</div>
                      <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-aubergine)' }}>
                        {requests.filter((r) => r.status === 'Accepted').length}
                      </div>
                    </div>
                  </div>
                  <div className="col-6 col-md-3">
                    <div className="av-card p-3 h-100">
                      <div className="small text-muted mb-1">Offers on selected</div>
                      <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        {offers.length}
                      </div>
                    </div>
                  </div>
                  <div className="col-6 col-md-3">
                    <div className="av-card p-3 h-100">
                      <div className="small text-muted mb-1">Total requests</div>
                      <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        {requests.length}
                      </div>
                    </div>
                  </div>
                </div>
              )}

              <div className="row g-3 mb-4">
                <div className="col-lg-6">
                <div className="av-card p-4 h-100 d-flex flex-column">
                  <div className="d-flex align-items-center justify-content-between mb-3">
                    <h2 className="h6 fw-bold mb-0">My requests</h2>
                    <span className="av-tag av-tag-cream" style={{ fontSize: '0.72rem' }}>
                      {requests.length}
                    </span>
                  </div>
                  {requests.length === 0 ? (
                    <EmptyState
                      title="No requests yet"
                      description="Search for a pro and request an estimate."
                    />
                  ) : (
                    <div
                      className="d-flex flex-column gap-2 pe-1"
                      style={{ maxHeight: 320, overflowY: 'auto' }}
                    >
                      {requests.map((r) => {
                        const rid = r.requestId || r.id;
                        const isSelected = (selectedRequest?.requestId || selectedRequest?.id) === rid;
                        return (
                          <div
                            key={rid}
                            className="p-3 rounded-3 border"
                            style={{
                              borderColor: isSelected ? 'var(--av-aubergine)' : 'var(--av-border)',
                              backgroundColor: isSelected ? 'var(--av-aubergine-soft)' : '#ffffff',
                            }}
                          >
                            <button
                              type="button"
                              className="w-100 text-start border-0 bg-transparent p-0 d-flex justify-content-between align-items-start gap-2"
                              onClick={() => handleSelectRequest(rid)}
                            >
                              <div className="min-w-0">
                                <div className="fw-bold small text-dark text-truncate">
                                  {r.categoryName || r.description}
                                </div>
                                <div className="small text-muted text-truncate">
                                  {r.providerName || r.locationLabel}
                                </div>
                              </div>
                              <span
                                className={`av-tag flex-shrink-0 ${
                                  r.status === 'Accepted'
                                    ? 'av-tag-success'
                                    : r.status === 'Negotiating'
                                      ? 'av-tag-aubergine'
                                      : 'av-tag-amber'
                                }`}
                              >
                                {r.status}
                              </span>
                            </button>
                            {(r.status === 'Open' || r.status === 'Negotiating') && (
                              <button
                                type="button"
                                onClick={() => handleCancelRequest(rid)}
                                className="btn btn-link p-0 text-danger small mt-2 text-decoration-none"
                              >
                                Cancel request
                              </button>
                            )}
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>
              </div>

              <div className="col-lg-6">
                <div className="av-card p-4 h-100">
                  <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                    <h2 className="h6 fw-bold mb-0">Negotiation &amp; offers</h2>
                    {selectedRequest?.request?.conversationId &&
                      selectedRequest.request.conversationStatus !== 'Cleared' && (
                        <Link
                          to={`/customer/messages/${selectedRequest.request.conversationId}`}
                          className="av-btn av-btn-outline py-1 px-2"
                          style={{ fontSize: '0.78rem' }}
                        >
                          Message provider
                        </Link>
                      )}
                    {selectedRequest?.request?.conversationStatus === 'Cleared' && (
                      <span className="av-badge av-badge-neutral" style={{ fontSize: '0.72rem' }}>
                        Chat cleared
                      </span>
                    )}
                  </div>
                  {!selectedRequest ? (
                    <p className="small text-muted">Select a request to view offers.</p>
                  ) : offers.length === 0 ? (
                    <p className="small text-muted">Waiting for provider offers on this request.</p>
                  ) : (
                    <div className="d-flex flex-column gap-3">
                      {offers.map((o) => {
                        const oid = o.offerId || o.id;
                        const amount = o.priceAmount ?? o.proposedPrice;
                        const isMine = user?.id != null && o.offeredByUserId === user.id;
                        const origAmount = o.originalServicePrice ?? (Number(amount) + Number(o.inspectionCreditAmount || 0));
                        return (
                          <div key={oid} className="p-3 rounded-3 border" style={{ borderColor: 'var(--av-border)' }}>
                            <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-1">
                              <div className="d-flex flex-wrap align-items-center gap-2">
                                <span className="fw-bold small">{formatPkr(amount)}</span>
                                {o.sourceInspectionId != null && (
                                  <span className="av-tag av-tag-aubergine" style={{ fontSize: '0.68rem' }}>
                                    Final Job Offer · After Inspection #{o.sourceInspectionId}
                                  </span>
                                )}
                              </div>
                              <span className="av-tag av-tag-aubergine">{o.status}</span>
                            </div>
                            {o.creditInspectionFee && (
                              <div className="p-2 rounded-2 small mb-2" style={{ backgroundColor: 'var(--av-cream-alt)', fontSize: '0.75rem' }}>
                                <div className="d-flex justify-content-between">
                                  <span className="text-muted">Original service price</span>
                                  <span>{formatPkr(origAmount)}</span>
                                </div>
                                <div className="d-flex justify-content-between">
                                  <span className="text-muted">Inspection fee credited</span>
                                  <span className="text-success fw-semibold">- {formatPkr(o.inspectionCreditAmount)}</span>
                                </div>
                                <div className="d-flex justify-content-between fw-bold border-top pt-1 mt-1">
                                  <span>Final amount payable</span>
                                  <span style={{ color: 'var(--av-aubergine)' }}>{formatPkr(amount)}</span>
                                </div>
                              </div>
                            )}
                            <div className="small text-muted mb-2">{formatDateTimePkt(o.proposedStartUtc)}</div>
                            {o.status === 'Pending' && (
                              <div className="d-flex flex-wrap gap-2">
                                {isMine ? (
                                  <button
                                    type="button"
                                    onClick={() => handleOfferAction(oid, 'withdraw')}
                                    className="av-btn av-btn-outline btn-sm py-1 px-2"
                                    style={{ fontSize: '0.78rem' }}
                                  >
                                    Withdraw offer
                                  </button>
                                ) : (
                                  <>
                                    <button
                                      type="button"
                                      onClick={() => handleOfferAction(oid, 'accept')}
                                      className="av-btn av-btn-aubergine av-btn-press btn-sm py-1 px-2"
                                      style={{ fontSize: '0.78rem' }}
                                    >
                                      Accept
                                    </button>
                                    <button
                                      type="button"
                                      onClick={() => {
                                        setCounterOfferId(oid);
                                        setCounterAmount(String(amount || ''));
                                      }}
                                      className="av-btn av-btn-outline av-btn-press btn-sm py-1 px-2"
                                      style={{ fontSize: '0.78rem' }}
                                    >
                                      Counter
                                    </button>
                                    <button
                                      type="button"
                                      onClick={() => handleOfferAction(oid, 'reject')}
                                      className="av-btn av-btn-ghost btn-sm py-1 px-2 text-danger"
                                      style={{ fontSize: '0.78rem' }}
                                    >
                                      Reject
                                    </button>
                                  </>
                                )}
                              </div>
                            )}

                            {counterOfferId === oid && (
                              <div className="d-flex gap-2 mt-2">
                                <input
                                  type="number"
                                  className="av-input av-input-rounded py-1"
                                  placeholder="PKR"
                                  value={counterAmount}
                                  onChange={(e) => setCounterAmount(e.target.value)}
                                />
                                <button
                                  type="button"
                                  onClick={() => handleOfferAction(oid, 'counter')}
                                  className="av-btn av-btn-coral btn-sm py-1"
                                >
                                  Send
                                </button>
                              </div>
                            )}
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>
              </div>
            </div>
            </>
          )}

          {initialTab === 'jobs' && (
            <>
              <div className="row g-3 mb-4">
                <div className="col-6 col-md-3">
                  <div className="av-card-gradient p-3 h-100">
                    <div className="small opacity-75 mb-1">Total Spent</div>
                    <div className="h4 fw-bold mb-1 text-white">{formatPkr(totalSpent)}</div>
                    <div className="small" style={{ color: 'rgba(255,255,255,0.85)', fontSize: '0.7rem' }}>
                      Jobs: {formatPkr(completedJobSpend)} &middot; Insp: {formatPkr(completedInspectionSpend)}
                    </div>
                  </div>
                </div>
                <div className="col-6 col-md-3">
                  <div className="av-card p-3 h-100">
                    <div className="small text-muted mb-1">Inspections</div>
                    <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-aubergine)' }}>
                      {totalInspectionsCount}
                    </div>
                  </div>
                </div>
                <div className="col-6 col-md-3">
                  <div className="av-card p-3 h-100">
                    <div className="small text-muted mb-1">Completed</div>
                    <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                      {completedJobs.length}
                    </div>
                  </div>
                </div>
                <div className="col-6 col-md-3">
                  <div className="av-card p-3 h-100">
                    <div className="small text-muted mb-1">All Jobs</div>
                    <div className="h3 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                      {jobs.length}
                    </div>
                  </div>
                </div>
              </div>

              <div className="av-card p-4">
                <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
                  <h2 className="h6 fw-bold mb-0">All jobs</h2>
                  <div className="d-flex gap-1">
                    {[
                      { key: 'all', label: `All (${jobs.length})` },
                      { key: 'active', label: `Active (${activeOrUpcomingJobs.length})` },
                      { key: 'completed', label: `Completed (${completedJobs.length})` },
                    ].map((tab) => (
                      <button
                        key={tab.key}
                        type="button"
                        onClick={() => setJobFilter(tab.key)}
                        className={`av-tag border py-1 ${
                          jobFilter === tab.key ? 'av-tag-aubergine' : 'bg-white text-dark'
                        }`}
                        style={{ cursor: 'pointer', fontSize: '0.76rem' }}
                      >
                        {tab.label}
                      </button>
                    ))}
                  </div>
                </div>

                {visibleJobs.length === 0 ? (
                  <EmptyState title="No jobs in this view" description="Switch filters or book a service to get started." />
                ) : (
                  <div className="d-flex flex-column gap-2">
                    {visibleJobs.map((j) => {
                      const jid = j.jobId || j.id;
                      return (
                        <div
                          key={jid}
                          className="d-flex flex-wrap align-items-center justify-content-between gap-3 p-3 rounded-3 border"
                          style={{ borderColor: 'var(--av-border)' }}
                        >
                          <div className="d-flex align-items-center gap-3 min-w-0">
                            <div className="av-avatar flex-shrink-0" style={{ width: 40, height: 40, fontSize: '0.82rem' }}>
                              {getInitials(j.providerName || 'PR')}
                            </div>
                            <div className="min-w-0">
                              <div className="fw-bold small text-dark">
                                {j.categoryName || 'Service job'} &middot; {j.providerName}
                              </div>
                              <div className="small text-muted">
                                {formatDateTimePkt(j.completedAtUtc || j.agreedStartUtc || j.scheduledStartUtc)} &middot;{' '}
                                <strong className="text-dark">{formatPkr(j.agreedPrice)}</strong>
                              </div>
                            </div>
                          </div>
                          <div className="d-flex align-items-center gap-2">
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
                                to={`/customer/messages/${j.conversationId}`}
                                className="av-btn av-btn-outline py-1 px-2"
                                style={{ fontSize: '0.78rem' }}
                              >
                                Message
                              </Link>
                            )}
                            {j.status === 'Completed' && (
                              j.hasReview ? (
                                <span
                                  className="av-badge av-badge-success"
                                  style={{ fontSize: '0.72rem' }}
                                >
                                  Reviewed
                                </span>
                              ) : (
                                <button
                                  type="button"
                                  onClick={() => openReviewModal(jid)}
                                  className="av-btn av-btn-aubergine py-1 px-2"
                                  style={{ fontSize: '0.78rem' }}
                                >
                                  Review
                                </button>
                              )
                            )}
                            {j.status === 'Accepted' && (
                              <button
                                type="button"
                                onClick={() => handleCancelJob(jid)}
                                className="btn btn-link btn-sm text-danger text-decoration-none p-0"
                              >
                                Cancel
                              </button>
                            )}
                            {j.status === 'InProgress' && (
                              <span className="small text-muted" style={{ fontSize: '0.74rem' }}>
                                In progress — cannot cancel
                              </span>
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
          {reviewJobId &&
            createPortal(
              <div
                className="av-modal-backdrop position-fixed d-flex align-items-center justify-content-center p-3"
                style={{
                  inset: 0,
                  width: '100vw',
                  height: '100dvh',
                  backgroundColor: 'rgba(19, 46, 38, 0.55)',
                  zIndex: 1080,
                  overflowY: 'auto',
                  overscrollBehavior: 'contain',
                }}
                role="dialog"
                aria-modal="true"
                aria-label="Write a review"
                data-testid="review-modal-backdrop"
                onMouseDown={(e) => {
                  if (e.target === e.currentTarget && !reviewSubmitting) {
                    closeReviewModal();
                  }
                }}
              >
                <div className="av-modal-dialog av-card p-4 w-100 my-auto" style={{ maxWidth: 440, boxShadow: 'var(--av-shadow-lg)' }}>
                  <div className="d-flex align-items-center justify-content-between mb-3">
                    <h2 className="h5 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                      Write a review
                    </h2>
                    <button
                      type="button"
                      onClick={closeReviewModal}
                      disabled={reviewSubmitting}
                      className="btn-close"
                      aria-label="Close review modal"
                    />
                  </div>
                  <form onSubmit={handleSubmitReview} className="d-flex flex-column gap-3">
                    <div>
                      <label htmlFor="review-job-select" className="form-label small fw-semibold mb-1">
                        Completed job
                      </label>
                      <select
                        id="review-job-select"
                        className="form-select av-select"
                        value={reviewJobId}
                        onChange={(e) => {
                          setReviewError(null);
                          setReviewJobId(Number(e.target.value));
                        }}
                      >
                        {(unreviewedCompletedJobs.length > 0 ? unreviewedCompletedJobs : completedJobs).map((j) => {
                          const jid = j.jobId || j.id;
                          return (
                            <option key={jid} value={jid}>
                              {j.providerName || 'Provider'} · {j.categoryName || 'Job'}
                            </option>
                          );
                        })}
                      </select>
                    </div>
                    <div>
                      <label htmlFor="review-rating-select" className="form-label small fw-semibold mb-1">
                        Rating
                      </label>
                      <select
                        id="review-rating-select"
                        className="form-select av-select"
                        value={reviewRating}
                        onChange={(e) => setReviewRating(e.target.value)}
                      >
                        {[5, 4, 3, 2, 1].map((n) => (
                          <option key={n} value={n}>
                            {n} {n === 1 ? 'star' : 'stars'}
                          </option>
                        ))}
                      </select>
                    </div>
                    <div>
                      <label htmlFor="review-comment-input" className="form-label small fw-semibold mb-1">
                        Comment (optional)
                      </label>
                      <textarea
                        id="review-comment-input"
                        rows={3}
                        className="av-textarea"
                        placeholder="Share how the service went..."
                        value={reviewComment}
                        onChange={(e) => setReviewComment(e.target.value)}
                      />
                    </div>
                    <ErrorBanner error={reviewError} />
                    <div className="d-flex justify-content-end gap-2 pt-1">
                      <button
                        type="button"
                        onClick={closeReviewModal}
                        disabled={reviewSubmitting}
                        className="av-btn av-btn-ghost btn-sm px-3"
                      >
                        Cancel
                      </button>
                      <button
                        type="submit"
                        disabled={reviewSubmitting}
                        className="av-btn av-btn-aubergine av-btn-press btn-sm px-4"
                      >
                        {reviewSubmitting ? 'Submitting...' : 'Submit review'}
                      </button>
                    </div>
                  </form>
                </div>
              </div>,
              document.body
            )}
        </>
      )}
    </div>
  );
}
