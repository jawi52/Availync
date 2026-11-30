import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { marketplaceApi } from '../services/marketplaceApi.js';
import { formatDateTimePkt, formatPkr } from '../utils/formatters.js';

export default function CustomerDashboardPage({ initialTab = 'overview' }) {
  const [summary, setSummary] = useState(null);
  const [requests, setRequests] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [selectedRequest, setSelectedRequest] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [actionError, setActionError] = useState(null);

  const [counterOfferId, setCounterOfferId] = useState(null);
  const [counterAmount, setCounterAmount] = useState('');

  const [reviewJobId, setReviewJobId] = useState(null);
  const [reviewRating, setReviewRating] = useState(5);
  const [reviewComment, setReviewComment] = useState('');
  const [reviewDoneMsg, setReviewDoneMsg] = useState(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [dash, reqs, jobList] = await Promise.all([
        marketplaceApi.getCustomerDashboard(),
        marketplaceApi.getMyRequests(1, 20),
        marketplaceApi.getMyJobs(1, 20),
      ]);
      setSummary(dash);
      const reqItems = reqs?.items || [];
      setRequests(reqItems);
      setJobs(jobList?.items || []);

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
  }, []);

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
      else if (action === 'counter') {
        await marketplaceApi.counterOffer(offerId, { proposedPrice: Number(counterAmount) });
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
    try {
      await marketplaceApi.cancelJob(jobId, 'Cancelled by customer');
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const handleSubmitReview = async (e) => {
    e.preventDefault();
    if (!reviewJobId) return;
    setActionError(null);
    setReviewDoneMsg(null);
    try {
      await marketplaceApi.submitReview(reviewJobId, Number(reviewRating), reviewComment.trim() || null);
      setReviewDoneMsg('Review submitted! Thank you for your feedback.');
      setReviewJobId(null);
      setReviewComment('');
      await loadData();
    } catch (err) {
      setActionError(err);
    }
  };

  const completedJobs = jobs.filter((j) => j.status === 'Completed');
  const activeOrUpcomingJobs = jobs.filter((j) => j.status === 'Accepted' || j.status === 'InProgress');
  const offers = selectedRequest?.offers || [];

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="h3 fw-bold mb-1">
            {initialTab === 'requests' ? 'My requests' : initialTab === 'jobs' ? 'My jobs' : 'Dashboard'}
          </h1>
          <p className="text-muted small mb-0">Track your requests, offers, and scheduled jobs.</p>
        </div>
        <Link to="/search" className="av-btn av-btn-aubergine av-btn-press">
          Find a provider
        </Link>
      </div>

      {loading && <LoadingState message="Loading customer dashboard..." />}
      <ErrorBanner error={error} onRetry={loadData} />
      <ErrorBanner error={actionError} />

      {!loading && !error && (
        <>

          {initialTab === 'overview' && (
            <div className="row g-3 mb-4">
              <div className="col-6 col-lg-3">
                <div className="av-card-gradient p-3 p-md-4 h-100">
                  <div className="small mb-2" style={{ color: 'rgba(255,255,255,0.85)' }}>
                    Open requests
                  </div>
                  <div className="display-6 fw-bold mb-1">
                    {(summary?.openRequests ?? 0) + (summary?.negotiatingRequests ?? 0)}
                  </div>
                  <div className="small" style={{ color: 'rgba(255,255,255,0.8)' }}>
                    waiting or negotiating
                  </div>
                </div>
              </div>
              <div className="col-6 col-lg-3">
                <div className="av-card p-3 p-md-4 h-100">
                  <div className="small text-muted mb-2">Active jobs</div>
                  <div className="display-6 fw-bold mb-1">
                    {(summary?.acceptedJobs ?? 0) + (summary?.inProgressJobs ?? 0)}
                  </div>
                  <div className="small text-muted">accepted or in progress</div>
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
                  <div className="small text-muted mb-2">Total requests</div>
                  <div className="display-6 fw-bold mb-1">{summary?.totalRequests ?? requests.length}</div>
                  <div className="small text-muted">all time</div>
                </div>
              </div>
            </div>
          )}

          {(initialTab === 'overview' || initialTab === 'requests') && (
            <div className="row g-3 mb-4">
              <div className="col-lg-4">
                <div className="av-card p-4 h-100">
                  <h2 className="h6 fw-bold mb-3">My requests</h2>
                  {requests.length === 0 ? (
                    <EmptyState
                      title="No requests yet"
                      description="Search for a pro and request an estimate."
                    />
                  ) : (
                    <div className="d-flex flex-column gap-2">
                      {requests.map((r) => {
                        const rid = r.requestId || r.id;
                        const isSelected = (selectedRequest?.requestId || selectedRequest?.id) === rid;
                        return (
                          <div
                            key={rid}
                            className={`p-3 rounded-3 border ${isSelected ? 'border-dark bg-light' : ''}`}
                            style={{ borderColor: 'var(--av-border)' }}
                          >
                            <button
                              type="button"
                              className="w-100 text-start border-0 bg-transparent p-0 d-flex justify-content-between align-items-start gap-2"
                              onClick={() => handleSelectRequest(rid)}
                            >
                              <div>
                                <div className="fw-bold small">{r.categoryName || r.description}</div>
                                <div className="small text-muted">{r.providerName || r.locationLabel}</div>
                              </div>
                              <span className="av-tag av-tag-amber">{r.status}</span>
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

              <div className="col-lg-4">
                <div className="av-card p-4 h-100">
                  <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                    <h2 className="h6 fw-bold mb-0">Negotiation</h2>
                    {selectedRequest?.request?.conversationId &&
                      selectedRequest.request.conversationStatus !== 'Cleared' && (
                        <Link
                          to={`/messages/${selectedRequest.request.conversationId}`}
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
                        return (
                          <div key={oid} className="p-3 rounded-3 border" style={{ borderColor: 'var(--av-border)' }}>
                            <div className="d-flex justify-content-between align-items-center mb-1">
                              <span className="fw-bold small">{formatPkr(o.proposedPrice)}</span>
                              <span className="av-tag av-tag-aubergine">{o.status}</span>
                            </div>
                            <div className="small text-muted mb-2">{formatDateTimePkt(o.proposedStartUtc)}</div>
                            {(o.status === 'Pending' || o.status === 'Countered') && (
                              <div className="d-flex flex-wrap gap-2">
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
                                    setCounterAmount(String(o.proposedPrice || ''));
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

              <div className="col-lg-4">
                <div className="av-card-dark p-4 h-100 d-flex flex-column justify-content-between">
                  <div>
                    <h2 className="h5 fw-bold mb-2">Leave a review</h2>
                    <p className="small mb-3" style={{ color: 'rgba(255,255,255,0.8)' }}>
                      {completedJobs.length > 0
                        ? 'Your completed jobs can be reviewed to help other customers across Pakistan.'
                        : 'Once a job is completed, you can rate and review the provider here.'}
                    </p>
                  </div>

                  {reviewDoneMsg && (
                    <div className="alert alert-success py-2 small">{reviewDoneMsg}</div>
                  )}

                  {reviewJobId ? (
                    <form onSubmit={handleSubmitReview} className="d-flex flex-column gap-2">
                      <select
                        className="av-select av-input-rounded py-1"
                        value={reviewRating}
                        onChange={(e) => setReviewRating(e.target.value)}
                      >
                        {[5, 4, 3, 2, 1].map((n) => (
                          <option key={n} value={n}>
                            {n} stars
                          </option>
                        ))}
                      </select>
                      <textarea
                        rows={2}
                        className="av-textarea py-1"
                        placeholder="Share how the job went..."
                        value={reviewComment}
                        onChange={(e) => setReviewComment(e.target.value)}
                      />
                      <div className="d-flex gap-2">
                        <button type="submit" className="av-btn av-btn-white btn-sm">
                          Submit
                        </button>
                        <button
                          type="button"
                          onClick={() => setReviewJobId(null)}
                          className="av-btn av-btn-ghost text-white btn-sm"
                        >
                          Cancel
                        </button>
                      </div>
                    </form>
                  ) : (
                    completedJobs.length > 0 && (
                      <button
                        type="button"
                        onClick={() => setReviewJobId(completedJobs[0].jobId || completedJobs[0].id)}
                        className="av-btn av-btn-white av-btn-press align-self-start"
                      >
                        Write a review
                      </button>
                    )
                  )}
                </div>
              </div>
            </div>
          )}

          <div className="av-card p-4">
            <h2 className="h6 fw-bold mb-3">
              {initialTab === 'jobs' ? 'All jobs' : 'Upcoming & active jobs'}
            </h2>
            {(initialTab === 'jobs' ? jobs : activeOrUpcomingJobs).length === 0 ? (
              <p className="small text-muted mb-0">No jobs to show yet.</p>
            ) : (
              <div className="d-flex flex-column gap-2">
                {(initialTab === 'jobs' ? jobs : activeOrUpcomingJobs).map((j) => {
                  const jid = j.jobId || j.id;
                  return (
                    <div
                      key={jid}
                      className="d-flex flex-wrap align-items-center justify-content-between gap-3 py-2 border-bottom"
                      style={{ borderColor: 'var(--av-border)' }}
                    >
                      <div>
                        <div className="fw-bold small">
                          {j.categoryName || 'Service job'} &middot; {formatDateTimePkt(j.agreedStartUtc || j.scheduledStartUtc)}
                        </div>
                        <div className="small text-muted">
                          {j.providerName} &middot; {formatPkr(j.agreedPrice)}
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
                            onClick={() => handleCancelJob(jid)}
                            className="btn btn-link btn-sm text-danger text-decoration-none p-0"
                          >
                            Cancel
                          </button>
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
    </div>
  );
}
