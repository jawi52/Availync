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

function getDefaultPktDateAndTimes(startHour = 10, durationHours = 1) {
  const nowPkt = new Date(Date.now() + 5 * 60 * 60 * 1000);
  const target = new Date(nowPkt.getTime() + 24 * 60 * 60 * 1000);
  while (target.getUTCDay() === 0 || target.getUTCDay() === 6) {
    target.setUTCDate(target.getUTCDate() + 1);
  }
  const yyyy = target.getUTCFullYear();
  const mm = String(target.getUTCMonth() + 1).padStart(2, '0');
  const dd = String(target.getUTCDate()).padStart(2, '0');
  const startStr = `${String(startHour).padStart(2, '0')}:00`;
  const endStr = `${String(Math.min(23, startHour + durationHours)).padStart(2, '0')}:00`;
  return { date: `${yyyy}-${mm}-${dd}`, startTime: startStr, endTime: endStr };
}

function pktDateTimeToUtcIso(dateStr, timeStr) {
  const dt = new Date(`${dateStr}T${timeStr}:00+05:00`);
  if (Number.isNaN(dt.getTime())) return null;
  return dt.toISOString();
}

function inspectionStatusTagClass(status) {
  if (status === 'Completed' || status === 'Accepted') return 'av-tag-success';
  if (status === 'InProgress' || status === 'Pending') return 'av-tag-amber';
  if (status === 'Cancelled' || status === 'Rejected') return 'av-tag-danger';
  return 'av-tag-aubergine';
}

function canSendFinalOfferForInspection(si) {
  if (!si || si.status !== 'Completed') return false;
  if (typeof si.canSendFinalOffer === 'boolean') return si.canSendFinalOffer;
  if (si.hasLiveFinalOffer || si.jobId) return false;
  if (si.requestStatus && si.requestStatus !== 'Open' && si.requestStatus !== 'Negotiating') return false;
  return true;
}

function canSendFinalOfferForRequest(r, matchedInsp) {
  if (!r || !r.completedInspectionId) return false;
  if (r.status !== 'Open' && r.status !== 'Negotiating') return false;
  if (r.jobId || r.activeOfferId) return false;
  if (matchedInsp) return canSendFinalOfferForInspection(matchedInsp);
  return true;
}

function getFinalJobBadgeForInspection(si) {
  if (!si || si.status !== 'Completed') return null;
  if (si.jobStatus === 'Completed') return { label: 'Final job completed', cls: 'av-tag-success' };
  if (si.jobStatus === 'InProgress') return { label: 'Final job in progress', cls: 'av-tag-amber' };
  if (si.jobStatus === 'Accepted') return { label: 'Final job booked', cls: 'av-tag-aubergine' };
  if (si.requestStatus === 'Cancelled') return { label: 'Request cancelled', cls: 'av-tag-danger' };
  if (si.hasLiveFinalOffer) return { label: 'Final offer sent', cls: 'av-tag-aubergine' };
  return null;
}

export default function ProviderDashboardPage({ initialTab = 'overview' }) {
  const { user } = useAuth();
  const [summary, setSummary] = useState(null);
  const [profile, setProfile] = useState(null);
  const [rules, setRules] = useState([]);
  const [inbox, setInbox] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [inspections, setInspections] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [actionError, setActionError] = useState(null);
  const [actionSuccess, setActionSuccess] = useState('');
  const [isDraftMode, setIsDraftMode] = useState(false);

  const [offerReqId, setOfferReqId] = useState(null);
  const [offerPrice, setOfferPrice] = useState('');
  const [offerNotes, setOfferNotes] = useState('');
  const [offerSubmitting, setOfferSubmitting] = useState(false);

  const [inspReqId, setInspReqId] = useState(null);
  const [inspFee, setInspFee] = useState('');
  const [inspDate, setInspDate] = useState(() => getDefaultPktDateAndTimes(10, 1).date);
  const [inspStartTime, setInspStartTime] = useState('10:00');
  const [inspEndTime, setInspEndTime] = useState('11:00');
  const [inspScope, setInspScope] = useState('');
  const [inspSubmitting, setInspSubmitting] = useState(false);

  const [finalOfferInsp, setFinalOfferInsp] = useState(null);
  const [finalOriginalPrice, setFinalOriginalPrice] = useState('');
  const [finalCreditFee, setFinalCreditFee] = useState(false);
  const [finalDate, setFinalDate] = useState(() => getDefaultPktDateAndTimes(11, 2).date);
  const [finalStartTime, setFinalStartTime] = useState('11:00');
  const [finalEndTime, setFinalEndTime] = useState('13:00');
  const [finalScope, setFinalScope] = useState('');
  const [finalSubmitting, setFinalSubmitting] = useState(false);

  const [cancelInspId, setCancelInspId] = useState(null);
  const [cancelInspReason, setCancelInspReason] = useState('');
  const [busyInspId, setBusyInspId] = useState(null);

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
    setInspections([]);
    try {
      const prof = await providersApi.getMyProfile().catch((err) => {
        if (err?.status === 404) return null;
        throw err;
      });
      setProfile(prof);

      const draft = !prof || prof.profileStatus !== 'Active';
      setIsDraftMode(draft);

      const [ruleList, jobList, inspList] = await Promise.all([
        prof && prof.profileStatus !== 'Suspended' ? availabilityApi.getRules() : Promise.resolve([]),
        marketplaceApi.getMyJobs(1, 50, '', 'provider'),
        marketplaceApi.getMyInspections(1, 50, '', 'provider'),
      ]);
      setRules(Array.isArray(ruleList) ? ruleList : []);
      const rawJobs = jobList?.items || [];
      const providerOnlyJobs =
        currentUserId == null
          ? rawJobs
          : rawJobs.filter((j) => Number(j.providerUserId) === currentUserId);
      setJobs(providerOnlyJobs);

      const rawInsp = inspList?.items || [];
      const providerOnlyInsp =
        currentUserId == null
          ? rawInsp
          : rawInsp.filter((si) => Number(si.providerUserId) === currentUserId);
      setInspections(providerOnlyInsp);
      setFinalOfferInsp((prev) => {
        if (!prev) return null;
        const latest = providerOnlyInsp.find((si) => si.inspectionId === prev.inspectionId);
        return latest && canSendFinalOfferForInspection(latest) ? latest : null;
      });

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

  const openProposeInspection = (reqObj) => {
    const rid = reqObj.requestId || reqObj.id;
    const defaults = getDefaultPktDateAndTimes(10, 1);
    setOfferReqId(null);
    setFinalOfferInsp(null);
    setInspReqId(rid);
    setInspFee('');
    setInspDate(defaults.date);
    setInspStartTime(defaults.startTime);
    setInspEndTime(defaults.endTime);
    setInspScope(`On-site diagnostic inspection for: ${reqObj.description || 'customer request'}`);
    setActionError(null);
  };

  const handleProposeInspection = async (e) => {
    e.preventDefault();
    if (!inspReqId) return;
    setActionError(null);
    setActionSuccess('');
    const startUtc = pktDateTimeToUtcIso(inspDate, inspStartTime);
    const endUtc = pktDateTimeToUtcIso(inspDate, inspEndTime);
    if (!startUtc || !endUtc || endUtc <= startUtc) {
      setActionError(new Error('Please choose a valid inspection date and time window where end time is after start time.'));
      return;
    }
    setInspSubmitting(true);
    try {
      await marketplaceApi.proposeInspection(inspReqId, {
        feeAmount: Number(inspFee),
        proposedStartUtc: startUtc,
        proposedEndUtc: endUtc,
        scopeDescription: inspScope.trim(),
      });
      setInspReqId(null);
      setInspFee('');
      setInspScope('');
      setActionSuccess('Paid inspection proposal sent to the customer.');
      await loadData();
    } catch (err) {
      setActionError(err);
    } finally {
      setInspSubmitting(false);
    }
  };

  const openFinalOfferForm = (inspObj) => {
    const defaults = getDefaultPktDateAndTimes(11, 2);
    setOfferReqId(null);
    setInspReqId(null);
    setFinalOfferInsp(inspObj);
    setFinalOriginalPrice('');
    setFinalCreditFee(false);
    setFinalDate(defaults.date);
    setFinalStartTime(defaults.startTime);
    setFinalEndTime(defaults.endTime);
    setFinalScope(`Final service scope after Inspection #${inspObj.inspectionId}`);
    setActionError(null);
  };

  const handleSendFinalOffer = async (e) => {
    e.preventDefault();
    if (!finalOfferInsp) return;
    setActionError(null);
    setActionSuccess('');
    const orig = Number(finalOriginalPrice);
    const fee = Number(finalOfferInsp.feeAmount) || 0;
    if (!Number.isFinite(orig) || orig <= 0) {
      setActionError(new Error('Enter a valid original service price greater than zero.'));
      return;
    }
    if (finalCreditFee && orig <= fee) {
      setActionError(new Error(`Original service price must exceed the inspection fee paid (${formatPkr(fee)}) when applying credit.`));
      return;
    }
    const startUtc = pktDateTimeToUtcIso(finalDate, finalStartTime);
    const endUtc = pktDateTimeToUtcIso(finalDate, finalEndTime);
    if (!startUtc || !endUtc || endUtc <= startUtc) {
      setActionError(new Error('Please choose a valid final job date and time window where end time is after start time.'));
      return;
    }
    setFinalSubmitting(true);
    try {
      await marketplaceApi.sendFinalOfferFromInspection(finalOfferInsp.inspectionId, {
        originalServicePrice: orig,
        creditInspectionFee: finalCreditFee,
        proposedStartUtc: startUtc,
        proposedEndUtc: endUtc,
        scopeDescription: finalScope.trim(),
      });
      setFinalOfferInsp(null);
      setFinalOriginalPrice('');
      setFinalCreditFee(false);
      setFinalScope('');
      setActionSuccess('Final job offer sent to the customer.');
      await loadData();
    } catch (err) {
      setActionError(err);
    } finally {
      setFinalSubmitting(false);
    }
  };

  const handleInspectionAction = async (inspectionId, action, reasonText = '') => {
    setActionError(null);
    setActionSuccess('');
    setBusyInspId(inspectionId);
    try {
      if (action === 'start') {
        await marketplaceApi.startInspection(inspectionId);
        setActionSuccess(`Inspection #${inspectionId} started.`);
      } else if (action === 'complete') {
        await marketplaceApi.completeInspection(inspectionId);
        setActionSuccess(`Inspection #${inspectionId} completed. You can now send the final job offer.`);
      } else if (action === 'cancel') {
        await marketplaceApi.cancelInspection(inspectionId, reasonText.trim() || 'Cancelled by provider');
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

  const completedInspections = useMemo(() => inspections.filter((si) => si.status === 'Completed'), [inspections]);
  const activeInspections = useMemo(
    () => inspections.filter((si) => si.status === 'Pending' || si.status === 'Accepted' || si.status === 'InProgress'),
    [inspections]
  );
  const totalInspectionsCount = summary?.totalInspections ?? inspections.length;
  const completedInspCount = summary?.completedInspections ?? completedInspections.length;
  const activeInspCount = activeInspections.length;

  const completedJobValue = summary?.completedJobValuePkr ?? completedJobs.reduce((acc, j) => acc + (Number(j.agreedPrice) || 0), 0);
  const completedInspValue = summary?.completedInspectionValuePkr ?? completedInspections.reduce((acc, si) => acc + (Number(si.feeAmount) || 0), 0);
  const totalEarnings = summary?.totalEarningsPkr ?? (completedJobValue + completedInspValue);

  const finalOrigNum = Number(finalOriginalPrice) || 0;
  const finalFeePaidNum = finalOfferInsp ? Number(finalOfferInsp.feeAmount) || 0 : 0;
  const finalCreditNum = finalCreditFee ? finalFeePaidNum : 0;
  const finalPayableNum = Math.max(0, finalOrigNum - finalCreditNum);

  const totalPipeline = Math.max(1, completedCount + activeCount + openReqCount);
  const completionPct = Math.round((completedCount / totalPipeline) * 100);
  const activePct = Math.round((activeCount / totalPipeline) * 100);
  const arcLen = 219.91;
  const completedArc = (completionPct / 100) * arcLen;
  const activeArc = (activePct / 100) * arcLen;

  const renderInspectionsSection = () => (
    <div className="av-card p-4 mb-4 overflow-hidden min-w-0">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
        <div>
          <h2 className="h6 fw-bold mb-0">Inspections</h2>
          <p className="small text-muted mb-0" style={{ fontSize: '0.76rem' }}>
            Paid inspection visits tracked separately from regular jobs.
          </p>
        </div>
        <span className="av-tag av-tag-cream" style={{ fontSize: '0.72rem' }}>
          {inspections.length} total
        </span>
      </div>

      {inspections.length === 0 ? (
        <p className="small text-muted mb-0">No inspections proposed yet. Use &ldquo;Propose Inspection&rdquo; on an open request when a site visit is needed.</p>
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
                    {getInitials(si.customerName || 'CU')}
                  </div>
                  <div className="min-w-0">
                    <div className="fw-bold small text-dark">
                      Inspection #{sid} &middot; Request #{si.requestId} &middot; {si.categoryName}
                    </div>
                    <div className="small text-muted">
                      {si.customerName} &middot; <strong className="text-dark">{formatPkr(si.feeAmount)}</strong> &middot; {formatDateTimePkt(si.proposedStartUtc)}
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
                      to={`/provider/messages/${si.conversationId}`}
                      className="av-btn av-btn-outline py-1 px-2"
                      style={{ fontSize: '0.78rem' }}
                    >
                      Message
                    </Link>
                  )}
                  {si.status === 'Accepted' && (
                    <button
                      type="button"
                      disabled={busyInspId === sid}
                      onClick={() => handleInspectionAction(sid, 'start')}
                      className="av-btn av-btn-aubergine btn-sm py-1 px-2"
                      style={{ fontSize: '0.78rem' }}
                    >
                      {busyInspId === sid ? 'Working...' : 'Start'}
                    </button>
                  )}
                  {si.status === 'InProgress' && (
                    <>
                      <button
                        type="button"
                        disabled={busyInspId === sid}
                        onClick={() => handleInspectionAction(sid, 'complete')}
                        className="av-btn av-btn-coral btn-sm py-1 px-2"
                        style={{ fontSize: '0.78rem' }}
                      >
                        {busyInspId === sid ? 'Working...' : 'Complete'}
                      </button>
                      <span className="small text-muted" style={{ fontSize: '0.74rem' }}>
                        In progress — cannot cancel
                      </span>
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
                  {canSendFinalOfferForInspection(si) && (
                    <button
                      type="button"
                      onClick={() => openFinalOfferForm(si)}
                      className="av-btn av-btn-aubergine av-btn-press btn-sm py-1 px-3"
                      style={{ fontSize: '0.78rem' }}
                    >
                      Send Final Job Offer
                    </button>
                  )}
                  {!canSendFinalOfferForInspection(si) && (() => {
                    const badge = getFinalJobBadgeForInspection(si);
                    return badge ? (
                      <span className={`av-tag ${badge.cls}`} style={{ fontSize: '0.72rem' }}>
                        {badge.label}
                      </span>
                    ) : null;
                  })()}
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
                        Total Earnings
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
                    <div className="fw-bold mb-2 text-white text-nowrap" style={{ fontSize: 'clamp(1.25rem, 1.9vw, 1.7rem)', lineHeight: 1.15 }}>
                      {formatPkr(totalEarnings)}
                    </div>
                    <div className="small" style={{ color: 'rgba(255,255,255,0.86)', fontSize: '0.73rem', lineHeight: 1.35 }}>
                      Jobs: {formatPkr(completedJobValue)} &middot; Inspections: {formatPkr(completedInspValue)}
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
                      {completedCount} completed &middot; {activeCount} active
                    </div>
                  </div>
                </div>

                <div className="col-6 col-lg-3">
                  <div className="av-card p-4 h-100 d-flex flex-column justify-content-between">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <span className="small fw-semibold text-dark">Inspections</span>
                      <Link
                        to="/provider/jobs"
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

                <div className="col-lg-4 min-w-0">
                  <div className="av-card p-4 h-100 d-flex flex-column min-w-0 overflow-hidden">
                    <div className="d-flex align-items-center justify-content-between gap-2 mb-3">
                      <h2 className="h6 fw-bold mb-0 min-w-0 text-truncate" style={{ color: 'var(--av-dark)' }}>
                        Incoming Requests
                      </h2>
                      <Link to="/provider/requests" className="small text-decoration-none fw-semibold flex-shrink-0" style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}>
                        View all
                      </Link>
                    </div>

                    {inbox.length === 0 ? (
                      <p className="small text-muted my-auto text-center py-3">No incoming requests right now.</p>
                    ) : (
                      <div className="d-flex flex-column gap-3 my-auto min-w-0">
                        {inbox.slice(0, 3).map((r) => {
                          const rid = r.requestId || r.id;
                          const matchedInsp = r.completedInspectionId
                            ? inspections.find((si) => si.inspectionId === r.completedInspectionId)
                            : null;
                          const allowFinalOffer = canSendFinalOfferForRequest(r, matchedInsp);
                          const finalBadge = matchedInsp ? getFinalJobBadgeForInspection(matchedInsp) : null;
                          return (
                            <div key={rid} className="pb-2 border-bottom min-w-0" style={{ borderColor: 'var(--av-border)' }}>
                              <div className="d-flex justify-content-between align-items-start gap-2 min-w-0">
                                <div className="min-w-0 flex-grow-1">
                                  <div className="fw-semibold small text-dark text-truncate" title={r.description}>
                                    {r.description}
                                  </div>
                                  <div className="text-muted text-truncate" style={{ fontSize: '0.74rem' }} title={r.locationLabel || 'Customer request'}>
                                    {r.locationLabel || 'Customer request'}
                                  </div>
                                </div>
                                <span className="av-tag av-tag-amber flex-shrink-0" style={{ fontSize: '0.68rem' }}>
                                  {r.status}
                                </span>
                              </div>
                              {r.status === 'Open' && !r.activeInspectionId && !r.completedInspectionId && !r.activeOfferId && !r.jobId && (
                                <div className="d-flex flex-wrap gap-3 mt-1">
                                  <button
                                    type="button"
                                    onClick={() => openProposeInspection(r)}
                                    className="btn btn-link p-0 small fw-semibold text-decoration-none"
                                    style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}
                                  >
                                    Propose Inspection &rarr;
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => {
                                      setInspReqId(null);
                                      setFinalOfferInsp(null);
                                      setOfferReqId(rid);
                                    }}
                                    className="btn btn-link p-0 small fw-semibold text-decoration-none"
                                    style={{ color: 'var(--av-dark)', fontSize: '0.76rem' }}
                                  >
                                    Send Job Offer &rarr;
                                  </button>
                                </div>
                              )}
                              {r.activeInspectionId && (
                                <div className="small text-muted mt-1" style={{ fontSize: '0.74rem' }}>
                                  Inspection #{r.activeInspectionId} ({r.activeInspectionStatus})
                                </div>
                              )}
                              {allowFinalOffer && (
                                <button
                                  type="button"
                                  onClick={() => {
                                    if (matchedInsp) openFinalOfferForm(matchedInsp);
                                  }}
                                  className="btn btn-link p-0 small fw-semibold text-decoration-none mt-1"
                                  style={{ color: 'var(--av-aubergine)', fontSize: '0.76rem' }}
                                >
                                  Send Final Job Offer &rarr;
                                </button>
                              )}
                              {!allowFinalOffer && finalBadge && (
                                <div className="mt-1">
                                  <span className={`av-tag ${finalBadge.cls}`} style={{ fontSize: '0.68rem' }}>
                                    {finalBadge.label}
                                  </span>
                                </div>
                              )}
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </div>

                <div className="col-lg-3">
                  <div className="av-card-wavy p-4 h-100 d-flex flex-column justify-content-between min-w-0 overflow-hidden">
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

              <div className="av-card p-4 mb-4 min-w-0 overflow-hidden">
                <h2 className="h6 fw-bold mb-3">All incoming requests</h2>
                {inbox.length === 0 ? (
                  <EmptyState title="Inbox empty" description="No customer requests have arrived yet." />
                ) : (
                  <div className="d-flex flex-column gap-3 min-w-0">
                    {inbox.map((r) => {
                      const rid = r.requestId || r.id;
                      const matchedInsp = r.completedInspectionId
                        ? inspections.find((si) => si.inspectionId === r.completedInspectionId)
                        : null;
                      const allowFinalOffer = canSendFinalOfferForRequest(r, matchedInsp);
                      const finalBadge = matchedInsp ? getFinalJobBadgeForInspection(matchedInsp) : null;
                      return (
                        <div key={rid} className="p-3 rounded-3 border min-w-0 overflow-hidden" style={{ borderColor: 'var(--av-border)' }}>
                          <div className="d-flex flex-wrap flex-sm-nowrap justify-content-between align-items-start gap-2 min-w-0">
                            <div className="min-w-0 flex-grow-1">
                              <div className="fw-bold av-wrap-anywhere">{r.description}</div>
                              <div className="small text-muted av-wrap-anywhere">
                                {r.locationLabel} &middot; {formatDateTimePkt(r.scheduledStartUtc)}
                              </div>
                            </div>
                            <span className="av-tag av-tag-amber flex-shrink-0">{r.status}</span>
                          </div>
                          <div className="d-flex flex-wrap gap-2 mt-2 align-items-center">
                            {r.status === 'Open' && !r.activeInspectionId && !r.completedInspectionId && !r.activeOfferId && !r.jobId && (
                              <>
                                <button
                                  type="button"
                                  onClick={() => openProposeInspection(r)}
                                  className="av-btn av-btn-outline av-btn-press btn-sm"
                                >
                                  Propose Inspection
                                </button>
                                <button
                                  type="button"
                                  onClick={() => {
                                    setInspReqId(null);
                                    setFinalOfferInsp(null);
                                    setOfferReqId(rid);
                                  }}
                                  className="av-btn av-btn-aubergine av-btn-press btn-sm"
                                >
                                  Send Job Offer
                                </button>
                              </>
                            )}
                            {r.activeInspectionId && (
                              <span className={`av-tag ${inspectionStatusTagClass(r.activeInspectionStatus)}`}>
                                Inspection #{r.activeInspectionId} &middot; {r.activeInspectionStatus}
                              </span>
                            )}
                            {r.completedInspectionId && (
                              <span className="av-tag av-tag-success">
                                Inspection #{r.completedInspectionId} Completed
                              </span>
                            )}
                            {allowFinalOffer && (
                              <button
                                type="button"
                                onClick={() => {
                                  if (matchedInsp) openFinalOfferForm(matchedInsp);
                                }}
                                className="av-btn av-btn-aubergine av-btn-press btn-sm"
                              >
                                Send Final Job Offer
                              </button>
                            )}
                            {!allowFinalOffer && finalBadge && (
                              <span className={`av-tag ${finalBadge.cls}`}>
                                {finalBadge.label}
                              </span>
                            )}
                            {!allowFinalOffer && !finalBadge && r.jobStatus && (
                              <span className={`av-tag ${r.jobStatus === 'Completed' ? 'av-tag-success' : 'av-tag-aubergine'}`}>
                                Job {r.jobStatus}
                              </span>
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

          {inspReqId && (
            <div className="av-card p-4 mb-4 border" style={{ borderColor: 'var(--av-aubergine)' }}>
              <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2">
                <h2 className="h6 fw-bold mb-0">Propose paid inspection for Request #{inspReqId}</h2>
                <span className="av-tag av-tag-amber" style={{ fontSize: '0.72rem' }}>
                  Paid inspection visit — not the final service quotation
                </span>
              </div>
              <p className="small text-muted mb-3">
                Once the customer accepts and you complete the inspection, you can send a linked Final Job Offer with an optional fee credit.
              </p>
              <form onSubmit={handleProposeInspection} className="row g-3 align-items-end">
                <div className="col-6 col-md-3">
                  <label htmlFor="insp-fee" className="form-label small fw-semibold">Inspection fee (PKR)</label>
                  <input
                    id="insp-fee"
                    type="number"
                    required
                    min="1"
                    step="any"
                    className="av-input av-input-rounded"
                    value={inspFee}
                    onChange={(e) => setInspFee(e.target.value)}
                    placeholder="e.g. 1000"
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="insp-date" className="form-label small fw-semibold">Visit date (PKT)</label>
                  <input
                    id="insp-date"
                    type="date"
                    required
                    className="av-input av-input-rounded"
                    value={inspDate}
                    onChange={(e) => setInspDate(e.target.value)}
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="insp-start" className="form-label small fw-semibold">Start time</label>
                  <input
                    id="insp-start"
                    type="time"
                    required
                    className="av-input av-input-rounded"
                    value={inspStartTime}
                    onChange={(e) => setInspStartTime(e.target.value)}
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="insp-end" className="form-label small fw-semibold">End time</label>
                  <input
                    id="insp-end"
                    type="time"
                    required
                    className="av-input av-input-rounded"
                    value={inspEndTime}
                    onChange={(e) => setInspEndTime(e.target.value)}
                  />
                </div>
                <div className="col-12 col-md-8">
                  <label htmlFor="insp-scope" className="form-label small fw-semibold">Inspection scope</label>
                  <input
                    id="insp-scope"
                    type="text"
                    required
                    maxLength={1000}
                    className="av-input av-input-rounded"
                    placeholder="Diagnose issue on-site and prepare an accurate quotation..."
                    value={inspScope}
                    onChange={(e) => setInspScope(e.target.value)}
                  />
                </div>
                <div className="col-12 col-md-4 d-flex gap-2">
                  <button type="submit" disabled={inspSubmitting} className="av-btn av-btn-aubergine av-btn-press btn-sm">
                    {inspSubmitting ? 'Sending...' : 'Send inspection proposal'}
                  </button>
                  <button
                    type="button"
                    onClick={() => setInspReqId(null)}
                    className="av-btn av-btn-ghost btn-sm"
                  >
                    Cancel
                  </button>
                </div>
              </form>
            </div>
          )}

          {finalOfferInsp && (
            <div className="av-card p-4 mb-4 border" style={{ borderColor: 'var(--av-aubergine)' }}>
              <div className="d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2">
                <h2 className="h6 fw-bold mb-0">
                  Send Final Job Offer &middot; After Inspection #{finalOfferInsp.inspectionId} (Request #{finalOfferInsp.requestId})
                </h2>
                <span className="av-tag av-tag-success" style={{ fontSize: '0.72rem' }}>
                  Inspection fee paid: {formatPkr(finalOfferInsp.feeAmount)}
                </span>
              </div>
              <form onSubmit={handleSendFinalOffer} className="row g-3 align-items-end">
                <div className="col-6 col-md-3">
                  <label htmlFor="final-orig-price" className="form-label small fw-semibold">Original service price (PKR)</label>
                  <input
                    id="final-orig-price"
                    type="number"
                    required
                    min="1"
                    step="any"
                    className="av-input av-input-rounded"
                    placeholder="e.g. 5000"
                    value={finalOriginalPrice}
                    onChange={(e) => setFinalOriginalPrice(e.target.value)}
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="final-date" className="form-label small fw-semibold">Job date (PKT)</label>
                  <input
                    id="final-date"
                    type="date"
                    required
                    className="av-input av-input-rounded"
                    value={finalDate}
                    onChange={(e) => setFinalDate(e.target.value)}
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="final-start" className="form-label small fw-semibold">Start time</label>
                  <input
                    id="final-start"
                    type="time"
                    required
                    className="av-input av-input-rounded"
                    value={finalStartTime}
                    onChange={(e) => setFinalStartTime(e.target.value)}
                  />
                </div>
                <div className="col-6 col-md-3">
                  <label htmlFor="final-end" className="form-label small fw-semibold">End time</label>
                  <input
                    id="final-end"
                    type="time"
                    required
                    className="av-input av-input-rounded"
                    value={finalEndTime}
                    onChange={(e) => setFinalEndTime(e.target.value)}
                  />
                </div>
                <div className="col-12">
                  <label htmlFor="final-scope" className="form-label small fw-semibold">Final job scope</label>
                  <input
                    id="final-scope"
                    type="text"
                    required
                    maxLength={1000}
                    className="av-input av-input-rounded"
                    value={finalScope}
                    onChange={(e) => setFinalScope(e.target.value)}
                  />
                </div>
                <div className="col-12">
                  <div className="form-check">
                    <input
                      id="credit-insp-fee"
                      type="checkbox"
                      className="form-check-input"
                      checked={finalCreditFee}
                      onChange={(e) => setFinalCreditFee(e.target.checked)}
                    />
                    <label htmlFor="credit-insp-fee" className="form-check-label small fw-semibold">
                      Credit inspection fee toward final job price
                    </label>
                  </div>
                </div>
                <div className="col-12 col-md-8">
                  <div className="p-3 rounded-3 border small" style={{ borderColor: 'var(--av-border)', backgroundColor: 'var(--av-cream-alt)' }}>
                    <div className="d-flex justify-content-between mb-1">
                      <span className="text-muted">Original service price</span>
                      <span className="fw-semibold">{formatPkr(finalOrigNum)}</span>
                    </div>
                    <div className="d-flex justify-content-between mb-1">
                      <span className="text-muted">Inspection fee paid</span>
                      <span>{formatPkr(finalFeePaidNum)}</span>
                    </div>
                    <div className="d-flex justify-content-between mb-1">
                      <span className="text-muted">Credit applied</span>
                      <span className={finalCreditFee ? 'text-success fw-semibold' : ''}>
                        {finalCreditFee ? `- ${formatPkr(finalCreditNum)}` : formatPkr(0)}
                      </span>
                    </div>
                    <div className="d-flex justify-content-between pt-1 border-top fw-bold">
                      <span>Final amount payable (job offer)</span>
                      <span style={{ color: 'var(--av-aubergine)' }}>{formatPkr(finalPayableNum)}</span>
                    </div>
                  </div>
                </div>
                <div className="col-12 col-md-4 d-flex gap-2 align-items-end">
                  <button type="submit" disabled={finalSubmitting} className="av-btn av-btn-coral av-btn-press btn-sm">
                    {finalSubmitting ? 'Sending...' : 'Send Final Job Offer'}
                  </button>
                  <button
                    type="button"
                    onClick={() => setFinalOfferInsp(null)}
                    className="av-btn av-btn-ghost btn-sm"
                  >
                    Cancel
                  </button>
                </div>
              </form>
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
                          <div className="fw-bold small d-flex flex-wrap align-items-center gap-2">
                            <span>{formatPkr(o.priceAmount)} · {o.offeredByName || (isMine ? 'You' : 'Customer')}</span>
                            {o.sourceInspectionId != null && (
                              <span className="av-tag av-tag-aubergine" style={{ fontSize: '0.68rem' }}>
                                Final Job Offer · After Inspection #{o.sourceInspectionId}
                              </span>
                            )}
                          </div>
                          {o.creditInspectionFee && (
                            <div className="small text-success mt-1" style={{ fontSize: '0.74rem' }}>
                              Original: {formatPkr(o.originalServicePrice ?? (Number(o.priceAmount) + Number(o.inspectionCreditAmount || 0)))} &middot; Credit: -{formatPkr(o.inspectionCreditAmount)} &middot; Payable: {formatPkr(o.priceAmount)}
                            </div>
                          )}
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

          {renderInspectionsSection()}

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
