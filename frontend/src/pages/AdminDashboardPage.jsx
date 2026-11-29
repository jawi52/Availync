import { useCallback, useEffect, useState } from 'react';
import { ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { adminApi } from '../services/adminApi.js';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { searchApi } from '../services/searchApi.js';

export default function AdminDashboardPage({ initialTab = 'overview' }) {
  const [summary, setSummary] = useState(null);
  const [engineHealth, setEngineHealth] = useState(null);
  const [reviews, setReviews] = useState([]);
  const [loading, setLoading] = useState(true);
  const [rebuilding, setRebuilding] = useState(false);
  const [error, setError] = useState(null);

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [dash, eng, revs] = await Promise.all([
        marketplaceApi.getAdminDashboard(),
        searchApi.getEngineHealth().catch(() => null),
        adminApi.getReviews({ page: 1, pageSize: 20 }).catch(() => ({ items: [] })),
      ]);
      setSummary(dash);
      setEngineHealth(eng);
      setReviews(revs?.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      loadAll();
    }, 0);
    return () => clearTimeout(id);
  }, [loadAll]);

  const handleRebuildIndex = async () => {
    setRebuilding(true);
    setError(null);
    try {
      await searchApi.rebuildEngine();
      await loadAll();
    } catch (err) {
      setError(err);
    } finally {
      setRebuilding(false);
    }
  };

  const handleToggleReview = async (reviewId, currentVisibility) => {
    setError(null);
    try {
      const makeVisible = currentVisibility === 'Hidden';
      await adminApi.setReviewVisibility(reviewId, makeVisible);
      await loadAll();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="h3 fw-bold mb-1">
            {initialTab === 'reviews' ? 'Reviews moderation' : 'Dashboard'}
          </h1>
          <p className="text-muted small mb-0">Monitor users, reviews and the matching engine.</p>
        </div>
        <button
          type="button"
          onClick={handleRebuildIndex}
          disabled={rebuilding}
          className="av-btn av-btn-dark av-btn-press px-4"
        >
          {rebuilding ? 'Rebuilding...' : 'Rebuild index'}
        </button>
      </div>

      {loading && <LoadingState message="Loading admin metrics..." />}
      <ErrorBanner error={error} onRetry={loadAll} />

      {!loading && !error && (
        <>
          {initialTab === 'overview' && (
            <>
              <div className="row g-3 mb-4">
                <div className="col-6 col-lg-3">
                  <div className="av-card p-3 p-md-4 h-100">
                    <div className="small text-muted mb-2">Users</div>
                    <div className="display-6 fw-bold mb-1">{summary?.totalUsers ?? 0}</div>
                    <div className="small text-muted">registered</div>
                  </div>
                </div>
                <div className="col-6 col-lg-3">
                  <div className="av-card p-3 p-md-4 h-100">
                    <div className="small text-muted mb-2">Providers</div>
                    <div className="display-6 fw-bold mb-1">{summary?.activeProviders ?? 0}</div>
                    <div className="small text-muted">active profiles</div>
                  </div>
                </div>
                <div className="col-6 col-lg-3">
                  <div className="av-card p-3 p-md-4 h-100">
                    <div className="small text-muted mb-2">Indexed providers</div>
                    <div className="display-6 fw-bold mb-1">{engineHealth?.activeProviderCount ?? 0}</div>
                    <div className="small text-muted">in the engine</div>
                  </div>
                </div>
                <div className="col-6 col-lg-3">
                  <div className="av-card p-3 p-md-4 h-100">
                    <div className="small text-muted mb-2">Hidden reviews</div>
                    <div className="display-6 fw-bold mb-1">{summary?.hiddenReviews ?? 0}</div>
                    <div className="small text-muted">moderated</div>
                  </div>
                </div>
              </div>

              <div className="row g-3 mb-4">
                <div className="col-lg-4">
                  <div className="av-card p-4 h-100">
                    <h2 className="h6 fw-bold mb-3">Engine health</h2>
                    <div className="d-flex flex-column gap-3">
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

                <div className="col-lg-4">
                  <div className="av-card p-4 h-100">
                    <h2 className="h6 fw-bold mb-3">Marketplace activity</h2>
                    <div className="d-flex flex-column gap-2 small">
                      <div className="d-flex justify-content-between py-1 border-bottom" style={{ borderColor: 'var(--av-border)' }}>
                        <span className="text-muted">Total requests</span>
                        <span className="fw-bold">{summary?.totalRequests ?? 0}</span>
                      </div>
                      <div className="d-flex justify-content-between py-1 border-bottom" style={{ borderColor: 'var(--av-border)' }}>
                        <span className="text-muted">Total jobs</span>
                        <span className="fw-bold">{summary?.totalJobs ?? 0}</span>
                      </div>
                      <div className="d-flex justify-content-between py-1">
                        <span className="text-muted">Completed jobs</span>
                        <span className="fw-bold">{summary?.completedJobs ?? 0}</span>
                      </div>
                    </div>
                  </div>
                </div>

                <div className="col-lg-4">
                  <div className="av-card p-4 h-100">
                    <h2 className="h6 fw-bold mb-3">Reviews to moderate</h2>
                    {reviews.length === 0 ? (
                      <p className="small text-muted mb-0">No reviews found.</p>
                    ) : (
                      <div className="d-flex flex-column gap-3">
                        {reviews.slice(0, 3).map((rev) => (
                          <div key={rev.reviewId} className="d-flex justify-content-between align-items-start gap-2">
                            <div>
                              <div className="fw-bold small">
                                &ldquo;{rev.comment || 'No comment'}&rdquo;
                              </div>
                              <div className="small text-muted">
                                {rev.providerName} &middot; {rev.rating} stars
                              </div>
                            </div>
                            <button
                              type="button"
                              onClick={() => handleToggleReview(rev.reviewId, rev.visibility)}
                              className="av-tag border-0"
                              style={{
                                backgroundColor:
                                  rev.visibility === 'Hidden' ? 'var(--av-danger-soft)' : 'var(--av-cream-alt)',
                                color: rev.visibility === 'Hidden' ? 'var(--av-danger)' : 'var(--av-dark)',
                                cursor: 'pointer',
                              }}
                            >
                              {rev.visibility === 'Hidden' ? 'Restore' : 'Hide'}
                            </button>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                </div>
              </div>
            </>
          )}

          {initialTab === 'reviews' && (
            <div className="av-card p-4">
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
                          onClick={() => handleToggleReview(rev.reviewId, rev.visibility)}
                          className="av-btn av-btn-outline btn-sm py-1 px-3"
                        >
                          {rev.visibility === 'Hidden' ? 'Restore review' : 'Hide review'}
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}
        </>
      )}
    </div>
  );
}
