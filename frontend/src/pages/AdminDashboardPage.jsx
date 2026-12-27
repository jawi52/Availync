import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { adminApi } from '../services/adminApi.js';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { searchApi } from '../services/searchApi.js';

function ArrowUpRightIcon({ size = 14 }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <line x1="7" y1="17" x2="17" y2="7" />
      <polyline points="7 7 17 7 17 17" />
    </svg>
  );
}

export default function AdminDashboardPage({ initialTab = 'overview' }) {
  const [summary, setSummary] = useState(null);
  const [engineHealth, setEngineHealth] = useState(null);
  const [reviews, setReviews] = useState([]);
  const [reviewsTotal, setReviewsTotal] = useState(0);
  const [reviewsPage, setReviewsPage] = useState(1);
  const [reviewsVisibility, setReviewsVisibility] = useState('');
  const [reviewsSearch, setReviewsSearch] = useState('');
  const [auditLogs, setAuditLogs] = useState([]);
  const [auditTotal, setAuditTotal] = useState(0);
  const [auditPage, setAuditPage] = useState(1);
  const [busyReviewId, setBusyReviewId] = useState(null);
  const [loading, setLoading] = useState(true);
  const [rebuilding, setRebuilding] = useState(false);
  const [error, setError] = useState(null);
  const [showIndexedPros, setShowIndexedPros] = useState(false);
  const [indexedPros, setIndexedPros] = useState([]);
  const [indexedProsLoaded, setIndexedProsLoaded] = useState(false);
  const [indexedProsLoading, setIndexedProsLoading] = useState(false);
  const [indexedProsError, setIndexedProsError] = useState(null);
  const [indexedProsSearch, setIndexedProsSearch] = useState('');
  const [actionNotice, setActionNotice] = useState('');

  const reviewsPageSize = 15;
  const auditPageSize = 15;

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [dash, eng, revs, logs] = await Promise.all([
        marketplaceApi.getAdminDashboard(),
        searchApi.getEngineHealth().catch(() => null),
        adminApi.getReviews({
          page: reviewsPage,
          pageSize: reviewsPageSize,
          visibility: reviewsVisibility,
          search: reviewsSearch.trim(),
        }).catch(() => ({ items: [], totalCount: 0 })),
        adminApi.getAuditLogs(auditPage, auditPageSize).catch(() => ({ items: [], totalCount: 0 })),
      ]);
      setSummary(dash);
      setEngineHealth(eng);
      setReviews(revs?.items || []);
      setReviewsTotal(revs?.totalCount ?? (revs?.items?.length || 0));
      setAuditLogs(logs?.items || []);
      setAuditTotal(logs?.totalCount ?? (logs?.items?.length || 0));
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, [reviewsPage, reviewsVisibility, reviewsSearch, auditPage]);

  useEffect(() => {
    const id = setTimeout(() => {
      loadAll();
    }, 0);
    return () => clearTimeout(id);
  }, [loadAll]);

  const loadIndexedProviders = useCallback(async () => {
    setIndexedProsLoading(true);
    setIndexedProsError(null);
    try {
      const data = await searchApi.getIndexedProviders();
      setIndexedPros(Array.isArray(data?.providers) ? data.providers : []);
      setIndexedProsLoaded(true);
      setEngineHealth((prev) => ({
        ...(prev || {}),
        ready: data?.ready ?? prev?.ready,
        activeProviderCount: data?.activeProviderCount ?? prev?.activeProviderCount,
        categoryCount: data?.categoryCount ?? prev?.categoryCount,
        skillCount: data?.skillCount ?? prev?.skillCount,
      }));
    } catch (err) {
      setIndexedProsError(err);
    } finally {
      setIndexedProsLoading(false);
    }
  }, []);

  const handleToggleIndexedPros = async () => {
    const nextOpen = !showIndexedPros;
    setShowIndexedPros(nextOpen);
    if (nextOpen && !indexedProsLoading) {
      await loadIndexedProviders();
    }
  };

  const handleRebuildIndex = async () => {
    if (rebuilding) return;
    setRebuilding(true);
    setError(null);
    setActionNotice('');
    try {
      const res = await searchApi.rebuildEngine();
      await loadAll();
      if (showIndexedPros || indexedProsLoaded) {
        await loadIndexedProviders();
      }
      setActionNotice(
        `Search index rebuilt (${res?.activeProviderCount ?? 0} active indexed professionals).`
      );
    } catch (err) {
      setError(err);
    } finally {
      setRebuilding(false);
    }
  };

  const filteredIndexedPros = indexedPros.filter((p) => {
    const q = indexedProsSearch.trim().toLowerCase();
    if (!q) return true;
    const nameMatch = String(p.name || '').toLowerCase().includes(q);
    const catMatch = Array.isArray(p.categoryNames)
      && p.categoryNames.some((c) => String(c).toLowerCase().includes(q));
    return nameMatch || catMatch || String(p.providerId || '').includes(q);
  });

  const handleToggleReview = async (reviewId, currentVisibility) => {
    setError(null);
    setBusyReviewId(reviewId);
    try {
      const makeVisible = currentVisibility === 'Hidden';
      await adminApi.setReviewVisibility(reviewId, makeVisible);
      await loadAll();
    } catch (err) {
      setError(err);
    } finally {
      setBusyReviewId(null);
    }
  };

  const totalJobs = summary?.totalJobs ?? 0;
  const completedJobs = summary?.completedJobs ?? 0;
  const jobCompletionPct = totalJobs > 0 ? Math.round((completedJobs / totalJobs) * 100) : 0;
  const arcLen = 219.91;
  const completedArc = (jobCompletionPct / 100) * arcLen;

  return (
    <div className="av-page-enter">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            {initialTab === 'reviews' ? 'Reviews moderation' : 'Admin dashboard'}
          </h1>
          <p className="text-muted small mb-0">
            Monitor platform users, reviews moderation, and the matching search engine.
          </p>
        </div>
        <button
          type="button"
          onClick={handleRebuildIndex}
          disabled={rebuilding}
          className="av-btn av-btn-aubergine av-btn-press btn-sm px-4"
        >
          {rebuilding ? 'Rebuilding...' : 'Rebuild index'}
        </button>
      </div>

      {loading && <LoadingState message="Loading admin metrics..." />}
      <ErrorBanner error={error} onRetry={loadAll} />
      {actionNotice && (
        <div className="alert alert-success py-2 small d-flex align-items-center justify-content-between gap-2" role="status">
          <span>{actionNotice}</span>
          <button type="button" className="btn-close btn-sm" aria-label="Dismiss message" onClick={() => setActionNotice('')} />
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
                        Total Users
                      </span>
                      <Link
                        to="/admin/users"
                        className="av-kpi-arrow bg-white text-decoration-none"
                        style={{ color: 'var(--av-aubergine)' }}
                        aria-label="Manage users"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2 text-white">{summary?.totalUsers ?? 0}</div>
                    <div className="small" style={{ color: 'rgba(255,255,255,0.82)', fontSize: '0.75rem' }}>
                      registered accounts
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Active Providers</span>
                      <Link
                        to="/admin/users"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="View providers"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {summary?.activeProviders ?? 0}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      verified profiles
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div
                    className="av-card p-4 h-100 d-flex flex-column justify-content-between"
                    style={showIndexedPros ? { borderColor: 'var(--av-aubergine)', boxShadow: 'var(--av-shadow-md)' } : undefined}
                  >
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Indexed Pros</span>
                      <button
                        type="button"
                        onClick={handleToggleIndexedPros}
                        disabled={indexedProsLoading}
                        aria-expanded={showIndexedPros}
                        aria-controls="indexed-pros-panel"
                        aria-label="View indexed professionals"
                        className="av-kpi-arrow border text-dark bg-white"
                        style={{
                          borderColor: showIndexedPros ? 'var(--av-aubergine)' : 'var(--av-border)',
                          color: showIndexedPros ? 'var(--av-aubergine)' : undefined,
                          cursor: indexedProsLoading ? 'wait' : 'pointer',
                        }}
                      >
                        <ArrowUpRightIcon />
                      </button>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-aubergine)' }}>
                      {engineHealth?.activeProviderCount ?? 0}
                    </div>
                    <button
                      type="button"
                      onClick={handleToggleIndexedPros}
                      disabled={indexedProsLoading}
                      className="btn btn-link p-0 text-start small fw-semibold text-decoration-none"
                      style={{ color: 'var(--av-aubergine)', fontSize: '0.75rem' }}
                    >
                      {indexedProsLoading ? 'Loading indexed pros...' : showIndexedPros ? 'Hide indexed list' : 'View live indexed pros →'}
                    </button>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Hidden Reviews</span>
                      <Link
                        to="/admin/reviews"
                        className="av-kpi-arrow border text-dark text-decoration-none"
                        style={{ borderColor: 'var(--av-border)' }}
                        aria-label="Moderate reviews"
                      >
                        <ArrowUpRightIcon />
                      </Link>
                    </div>
                    <div className="h2 fw-bold mb-2" style={{ color: 'var(--av-dark)' }}>
                      {summary?.hiddenReviews ?? 0}
                    </div>
                    <div className="small text-muted" style={{ fontSize: '0.75rem' }}>
                      moderated items
                    </div>
                  </div>
                </div>
              </div>

              {/* Row 1b: Interactive Indexed Professionals Panel */}
              {showIndexedPros && (
                <div id="indexed-pros-panel" className="av-card p-4 mb-4 overflow-hidden min-w-0" data-testid="indexed-pros-panel">
                  <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
                    <div className="min-w-0">
                      <h2 className="h6 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
                        Indexed Professionals ({indexedPros.length})
                      </h2>
                      <p className="small text-muted mb-0">
                        Active, email-confirmed professionals currently loaded in the live search engine snapshot.
                      </p>
                    </div>
                    <div className="d-flex flex-wrap gap-2">
                      <button
                        type="button"
                        onClick={loadIndexedProviders}
                        disabled={indexedProsLoading || rebuilding}
                        className="av-btn av-btn-outline btn-sm py-1 px-3"
                      >
                        {indexedProsLoading ? 'Refreshing...' : 'Refresh list'}
                      </button>
                      <button
                        type="button"
                        onClick={handleRebuildIndex}
                        disabled={rebuilding || indexedProsLoading}
                        className="av-btn av-btn-aubergine btn-sm py-1 px-3"
                      >
                        {rebuilding ? 'Rebuilding...' : 'Rebuild index'}
                      </button>
                      <button
                        type="button"
                        onClick={() => setShowIndexedPros(false)}
                        className="av-btn av-btn-ghost btn-sm py-1 px-2"
                        aria-label="Close indexed professionals panel"
                      >
                        Close
                      </button>
                    </div>
                  </div>

                  <div className="mb-3" style={{ maxWidth: 320 }}>
                    <input
                      type="search"
                      className="av-input av-input-pill"
                      placeholder="Filter by name, category, or ID..."
                      aria-label="Filter indexed professionals"
                      value={indexedProsSearch}
                      onChange={(e) => setIndexedProsSearch(e.target.value)}
                    />
                  </div>

                  {indexedProsLoading && <LoadingState message="Loading indexed professionals..." />}
                  <ErrorBanner error={indexedProsError} onRetry={loadIndexedProviders} />

                  {!indexedProsLoading && !indexedProsError && filteredIndexedPros.length === 0 && (
                    <div className="p-4 rounded-3 text-center small text-muted" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
                      {indexedPros.length === 0
                        ? 'No eligible active professionals are currently indexed in the search engine.'
                        : 'No indexed professionals match your filter.'}
                    </div>
                  )}

                  {!indexedProsLoading && !indexedProsError && filteredIndexedPros.length > 0 && (
                    <div className="table-responsive">
                      <table className="table table-sm align-middle mb-0 small">
                        <thead>
                          <tr className="text-muted">
                            <th>Provider</th>
                            <th>Categories</th>
                            <th>Rating</th>
                            <th>Jobs</th>
                            <th>Radius</th>
                            <th>Skills</th>
                            <th>Coordinates</th>
                          </tr>
                        </thead>
                        <tbody>
                          {filteredIndexedPros.map((p) => (
                            <tr key={p.providerId}>
                              <td className="fw-semibold">
                                <Link
                                  to={`/providers/${p.providerId}`}
                                  className="text-decoration-none"
                                  style={{ color: 'var(--av-aubergine)' }}
                                >
                                  {p.name}
                                </Link>
                                <span className="text-muted ms-1" style={{ fontSize: '0.72rem' }}>
                                  #{p.providerId}
                                </span>
                              </td>
                              <td className="av-wrap-anywhere">
                                {Array.isArray(p.categoryNames) && p.categoryNames.length > 0
                                  ? p.categoryNames.join(', ')
                                  : 'None'}
                              </td>
                              <td className="text-nowrap">
                                {Number(p.rating || 0).toFixed(1)} ★ ({p.reviewCount ?? 0})
                              </td>
                              <td>{p.completedJobs ?? 0}</td>
                              <td className="text-nowrap">{p.serviceRadiusKm ?? 0} km</td>
                              <td>{p.skillCount ?? 0}</td>
                              <td className="text-muted text-nowrap">
                                {Number(p.latitude).toFixed(4)}, {Number(p.longitude).toFixed(4)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </div>
              )}

              {/* Row 2: Engine Health (4) + Marketplace Gauge (5) + Wavy Admin Actions (3) */}
              <div className="row g-3 mb-4">
                <div className="col-lg-4">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <h2 className="h6 fw-bold mb-3" style={{ color: 'var(--av-dark)' }}>
                      Engine Health
                    </h2>
                    <div className="d-flex flex-column gap-3 my-auto">
                      <div className="d-flex justify-content-between align-items-center">
                        <div>
                          <div className="fw-bold small">Service index</div>
                          <div className="small text-muted">{engineHealth?.categoryCount ?? 0} categories</div>
                        </div>
                        <span className={`av-tag ${engineHealth?.ready ? 'av-tag-success' : 'av-tag-amber'}`}>
                          {engineHealth?.ready ? 'Ready' : 'Loading'}
                        </span>
                      </div>
                      <div className="d-flex justify-content-between align-items-center">
                        <div>
                          <div className="fw-bold small">Spatial grid</div>
                          <div className="small text-muted">{engineHealth?.activeProviderCount ?? 0} providers</div>
                        </div>
                        <span className={`av-tag ${engineHealth?.ready ? 'av-tag-success' : 'av-tag-amber'}`}>
                          {engineHealth?.ready ? 'Ready' : 'Loading'}
                        </span>
                      </div>
                      <div className="d-flex justify-content-between align-items-center">
                        <div>
                          <div className="fw-bold small">Autocomplete trie</div>
                          <div className="small text-muted">{engineHealth?.skillCount ?? 0} skills</div>
                        </div>
                        <span className={`av-tag ${engineHealth?.ready ? 'av-tag-success' : 'av-tag-amber'}`}>
                          {engineHealth?.ready ? 'Ready' : 'Loading'}
                        </span>
                      </div>
                    </div>
                  </div>
                </div>

                <div className="col-lg-5">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between mb-2">
                      <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                        Marketplace Activity
                      </h2>
                      <span className="small text-muted" style={{ fontSize: '0.75rem' }}>
                        {summary?.totalRequests ?? 0} requests
                      </span>
                    </div>

                    <div className="d-flex flex-column align-items-center my-auto py-1">
                      <svg width="180" height="102" viewBox="0 0 180 102" aria-label={`${jobCompletionPct}% platform job completion`}>
                        <defs>
                          <pattern id="av-admin-stripe" width="6" height="6" patternTransform="rotate(45 0 0)" patternUnits="userSpaceOnUse">
                            <rect width="6" height="6" fill="#F4F8F6" />
                            <line x1="0" y1="0" x2="0" y2="6" stroke="#C9D9D2" strokeWidth="2.5" />
                          </pattern>
                        </defs>
                        <path
                          d="M 20 90 A 70 70 0 0 1 160 90"
                          fill="none"
                          stroke="url(#av-admin-stripe)"
                          strokeWidth="18"
                          strokeLinecap="round"
                        />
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
                          {jobCompletionPct}%
                        </text>
                        <text x="90" y="92" textAnchor="middle" fontSize="10" fontWeight="600" fill="#62706B">
                          Jobs Completed
                        </text>
                      </svg>
                    </div>

                    <div className="d-flex justify-content-center gap-4 small" style={{ fontSize: '0.74rem' }}>
                      <span className="text-muted">
                        Total Jobs: <strong className="text-dark">{totalJobs}</strong>
                      </span>
                      <span className="text-muted">
                        Completed: <strong style={{ color: 'var(--av-aubergine)' }}>{completedJobs}</strong>
                      </span>
                    </div>
                  </div>
                </div>

                <div className="col-lg-3">
                  <div className="av-card-wavy p-4 h-100 d-flex flex-column justify-content-between">
                    <div>
                      <div className="small fw-semibold mb-1" style={{ color: '#A7E8BE', fontSize: '0.72rem' }}>
                        Platform Controls
                      </div>
                      <h2 className="h5 fw-bold mb-2 text-white">Announcements</h2>
                      <p className="small mb-0" style={{ color: 'rgba(255,255,255,0.8)', fontSize: '0.78rem', lineHeight: 1.5 }}>
                        Broadcast updates to customers and providers across Pakistan.
                      </p>
                    </div>
                    <Link
                      to="/admin/announcements"
                      className="av-btn av-btn-white av-btn-press btn-sm w-100 justify-content-center mt-3"
                    >
                      Manage notices
                    </Link>
                  </div>
                </div>
              </div>

              {/* Row 3: Reviews Moderation Preview */}
              <div className="av-card p-4 mb-4">
                <div className="d-flex align-items-center justify-content-between mb-3">
                  <h2 className="h6 fw-bold mb-0" style={{ color: 'var(--av-dark)' }}>
                    Recent reviews to moderate
                  </h2>
                  <Link to="/admin/reviews" className="small text-decoration-none fw-semibold" style={{ color: 'var(--av-aubergine)', fontSize: '0.78rem' }}>
                    View all &rarr;
                  </Link>
                </div>
                {reviews.length === 0 ? (
                  <p className="small text-muted mb-0">No reviews found.</p>
                ) : (
                  <div className="d-flex flex-column gap-3">
                    {reviews.slice(0, 5).map((rev) => (
                      <div key={rev.reviewId} className="d-flex justify-content-between align-items-start gap-2 pb-2 border-bottom" style={{ borderColor: 'var(--av-border)' }}>
                        <div>
                          <div className="fw-bold small">
                            &ldquo;{rev.comment || 'No comment'}&rdquo;
                          </div>
                          <div className="small text-muted">
                            {rev.customerName} &rarr; {rev.providerName} &middot; {rev.rating} ★
                          </div>
                        </div>
                        <button
                          type="button"
                          disabled={busyReviewId === rev.reviewId}
                          onClick={() => handleToggleReview(rev.reviewId, rev.visibility)}
                          className="av-tag border-0 flex-shrink-0"
                          style={{
                            backgroundColor:
                              rev.visibility === 'Hidden' ? 'var(--av-danger-soft)' : 'var(--av-cream-alt)',
                            color: rev.visibility === 'Hidden' ? 'var(--av-danger)' : 'var(--av-dark)',
                            cursor: busyReviewId === rev.reviewId ? 'not-allowed' : 'pointer',
                            opacity: busyReviewId === rev.reviewId ? 0.65 : 1,
                          }}
                        >
                          {busyReviewId === rev.reviewId
                            ? 'Updating...'
                            : rev.visibility === 'Hidden'
                              ? 'Restore'
                              : 'Hide'}
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              {/* Row 4: Admin Audit Log */}
              <div className="av-card p-4">
                <h2 className="h6 fw-bold mb-3" style={{ color: 'var(--av-dark)' }}>
                  Recent Admin Audit Log
                </h2>
                {auditLogs.length === 0 ? (
                  <p className="small text-muted mb-0">No audit entries recorded yet.</p>
                ) : (
                  <div className="table-responsive">
                    <table className="table table-sm align-middle mb-0 small">
                      <thead>
                        <tr className="text-muted">
                          <th>Action</th>
                          <th>Target</th>
                          <th>Summary</th>
                          <th>Admin #</th>
                          <th>Time (UTC)</th>
                        </tr>
                      </thead>
                      <tbody>
                        {auditLogs.map((log) => (
                          <tr key={log.auditId}>
                            <td className="fw-semibold">{log.actionType}</td>
                            <td>{log.entityType}{log.entityId ? ` #${log.entityId}` : ''}</td>
                            <td className="text-muted">{log.summary}</td>
                            <td>#{log.adminUserId}</td>
                            <td className="text-muted">{String(log.createdAtUtc || '').replace('T', ' ').slice(0, 19)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
                {auditTotal > auditPageSize && (
                  <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 pt-3 mt-3 border-top small" style={{ borderColor: 'var(--av-border)' }}>
                    <span className="text-muted">
                      Page {auditPage} of {Math.max(1, Math.ceil(auditTotal / auditPageSize))} &middot; {auditTotal} entries
                    </span>
                    <div className="d-flex gap-2">
                      <button
                        type="button"
                        disabled={auditPage <= 1 || loading}
                        onClick={() => setAuditPage((p) => Math.max(1, p - 1))}
                        className="av-btn av-btn-outline btn-sm py-1 px-3"
                      >
                        Previous
                      </button>
                      <button
                        type="button"
                        disabled={auditPage >= Math.ceil(auditTotal / auditPageSize) || loading}
                        onClick={() => setAuditPage((p) => p + 1)}
                        className="av-btn av-btn-outline btn-sm py-1 px-3"
                      >
                        Next
                      </button>
                    </div>
                  </div>
                )}
              </div>
            </>
          )}

          {initialTab === 'reviews' && (
            <div className="av-card p-4">
              <div className="d-flex flex-wrap gap-2 mb-3">
                <input
                  type="search"
                  className="av-input av-input-pill"
                  style={{ maxWidth: 260 }}
                  placeholder="Search reviews..."
                  value={reviewsSearch}
                  onChange={(e) => {
                    setReviewsSearch(e.target.value);
                    setReviewsPage(1);
                  }}
                  aria-label="Search reviews"
                />
                <select
                  className="form-select av-select av-input-pill"
                  style={{ maxWidth: 180 }}
                  value={reviewsVisibility}
                  onChange={(e) => {
                    setReviewsVisibility(e.target.value);
                    setReviewsPage(1);
                  }}
                  aria-label="Filter reviews by visibility"
                >
                  <option value="">All visibility</option>
                  <option value="Visible">Visible</option>
                  <option value="Hidden">Hidden</option>
                </select>
              </div>
              {reviews.length === 0 ? (
                <p className="small text-muted mb-0">No reviews to moderate.</p>
              ) : (
                <div className="d-flex flex-column gap-3">
                  {reviews.map((rev) => (
                    <div
                      key={rev.reviewId}
                      className="d-flex flex-wrap justify-content-between align-items-center gap-3 pb-3 border-bottom"
                      style={{ borderColor: 'var(--av-border)' }}
                    >
                      <div>
                        <div className="fw-bold small">
                          {rev.customerName} &rarr; {rev.providerName} ({rev.rating} ★)
                        </div>
                        <div className="small text-muted">{rev.comment || 'No comment provided.'}</div>
                      </div>
                      <div className="d-flex align-items-center gap-2">
                        <span className={`av-tag ${rev.visibility === 'Hidden' ? 'av-tag-danger' : 'av-tag-success'}`}>
                          {rev.visibility}
                        </span>
                        <button
                          type="button"
                          disabled={busyReviewId === rev.reviewId}
                          onClick={() => handleToggleReview(rev.reviewId, rev.visibility)}
                          className="av-btn av-btn-outline btn-sm py-1 px-3"
                        >
                          {busyReviewId === rev.reviewId
                            ? 'Updating...'
                            : rev.visibility === 'Hidden'
                              ? 'Restore review'
                              : 'Hide review'}
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}
              {reviewsTotal > reviewsPageSize && (
                <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 pt-3 mt-3 border-top small" style={{ borderColor: 'var(--av-border)' }}>
                  <span className="text-muted">
                    Page {reviewsPage} of {Math.max(1, Math.ceil(reviewsTotal / reviewsPageSize))} &middot; {reviewsTotal} reviews
                  </span>
                  <div className="d-flex gap-2">
                    <button
                      type="button"
                      disabled={reviewsPage <= 1 || loading}
                      onClick={() => setReviewsPage((p) => Math.max(1, p - 1))}
                      className="av-btn av-btn-outline btn-sm py-1 px-3"
                    >
                      Previous
                    </button>
                    <button
                      type="button"
                      disabled={reviewsPage >= Math.ceil(reviewsTotal / reviewsPageSize) || loading}
                      onClick={() => setReviewsPage((p) => p + 1)}
                      className="av-btn av-btn-outline btn-sm py-1 px-3"
                    >
                      Next
                    </button>
                  </div>
                </div>
              )}
            </div>
          )}
        </>
      )}
    </div>
  );
}

// Displays admin KPIs, search-engine health, review moderation with filtering and pagination, and audit logs.
