import { useCallback, useEffect, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { notificationsApi } from '../services/notificationsApi.js';
import { formatDateTimePkt } from '../utils/formatters.js';

const EVENT_BADGE_MAP = {
  RequestCreated: { label: 'Request', cls: 'av-badge-info' },
  NewRequestOpportunity: { label: 'New Request', cls: 'av-badge-aubergine' },
  RequestUpdated: { label: 'Request', cls: 'av-badge-info' },
  RequestCancelled: { label: 'Cancelled', cls: 'av-badge-danger' },
  RequestCreatedAdmin: { label: 'Platform', cls: 'av-badge-neutral' },
  OfferSubmitted: { label: 'Offer', cls: 'av-badge-info' },
  OfferReceived: { label: 'New Offer', cls: 'av-badge-aubergine' },
  CounterOfferReceived: { label: 'Counter-offer', cls: 'av-badge-warning' },
  OfferAccepted: { label: 'Accepted', cls: 'av-badge-success' },
  OfferRejected: { label: 'Declined', cls: 'av-badge-danger' },
  OfferWithdrawn: { label: 'Withdrawn', cls: 'av-badge-neutral' },
  NegotiationClosed: { label: 'Negotiation', cls: 'av-badge-neutral' },
  InspectionProposed: { label: 'Inspection', cls: 'av-badge-aubergine' },
  InspectionAccepted: { label: 'Inspection Accepted', cls: 'av-badge-success' },
  InspectionRejected: { label: 'Inspection Declined', cls: 'av-badge-danger' },
  InspectionCancelled: { label: 'Inspection Cancelled', cls: 'av-badge-danger' },
  InspectionStarted: { label: 'Inspection In Progress', cls: 'av-badge-info' },
  InspectionCompleted: { label: 'Inspection Completed', cls: 'av-badge-success' },
  FinalOfferReceived: { label: 'Final Offer', cls: 'av-badge-aubergine' },
  FinalOfferSubmitted: { label: 'Final Offer Sent', cls: 'av-badge-info' },
  JobCreated: { label: 'Job Booked', cls: 'av-badge-success' },
  JobCreatedAdmin: { label: 'Platform', cls: 'av-badge-neutral' },
  JobStarted: { label: 'In Progress', cls: 'av-badge-info' },
  JobCompleted: { label: 'Completed', cls: 'av-badge-success' },
  JobCompletedAdmin: { label: 'Platform', cls: 'av-badge-neutral' },
  JobCancelled: { label: 'Job Cancelled', cls: 'av-badge-danger' },
  ReviewReceived: { label: 'Review', cls: 'av-badge-warning' },
  ReviewModerated: { label: 'Moderation', cls: 'av-badge-warning' },
  AccountSuspended: { label: 'Security', cls: 'av-badge-danger' },
  AccountReactivated: { label: 'Account', cls: 'av-badge-success' },
  ProviderStatusChanged: { label: 'Account', cls: 'av-badge-info' },
  ConversationReported: { label: 'Moderation', cls: 'av-badge-danger' },
  ConversationReportConfirmed: { label: 'Report', cls: 'av-badge-info' },
  NewMessage: { label: 'Message', cls: 'av-badge-aubergine' },
};

export default function NotificationsPage({ workspaceMode = null }) {
  const { isAdmin, hasProviderProfile, activeMode } = useAuth();
  const { subscribeNotifications, refreshUnreadCounts, setUnreadNotifications } = useRealtime();
  const navigate = useNavigate();
  const location = useLocation();
  const resolvedMode =
    workspaceMode ||
    (location.pathname.startsWith('/provider/notifications')
      ? 'provider'
      : location.pathname.startsWith('/customer/notifications')
        ? 'customer'
        : hasProviderProfile && activeMode === 'provider'
          ? 'provider'
          : 'customer');
  const messagesBasePath =
    resolvedMode === 'provider' ? '/provider/messages' : '/customer/messages';
  const apiRole = isAdmin ? '' : resolvedMode;

  const [items, setItems] = useState([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const [eventTypeFilter, setEventTypeFilter] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const pageSize = 20;

  const loadNotifications = useCallback(
    async (targetPage = 1, append = false) => {
      setLoading(true);
      setError(null);
      if (!append) {
        setItems([]);
      }
      try {
        const res = await notificationsApi.getNotifications({
          unreadOnly: unreadOnly ? true : null,
          eventType: eventTypeFilter,
          page: targetPage,
          pageSize,
          role: apiRole,
        });
        const rawItems = res?.items || [];
        const nextItems = apiRole
          ? rawItems.filter((n) => !n.audience || n.audience === apiRole || n.audience === 'account')
          : rawItems;
        setItems((prev) => {
          if (!append) return nextItems;
          const seen = new Set(prev.map((n) => n.notificationId));
          const uniqueNext = nextItems.filter((n) => !seen.has(n.notificationId));
          return [...prev, ...uniqueNext];
        });
        setTotalCount(Number(res?.totalCount || 0));
      } catch (err) {
        setError(err);
      } finally {
        setLoading(false);
      }
    },
    [unreadOnly, eventTypeFilter, apiRole]
  );

  useEffect(() => {
    const id = setTimeout(() => {
      loadNotifications(1, false);
    }, 0);
    return () => clearTimeout(id);
  }, [loadNotifications]);

  useEffect(() => {
    return subscribeNotifications((incoming) => {
      if (!incoming) return;
      if (eventTypeFilter && incoming.eventType !== eventTypeFilter) return;
      // Re-fetch from backend so role-scoped audience filtering stays authoritative.
      loadNotifications(1, false);
    });
  }, [subscribeNotifications, eventTypeFilter, loadNotifications]);

  const resolveDestination = (n) => {
    const type = n.relatedEntityType;
    const id = n.relatedEntityId;
    const isProviderContext = resolvedMode === 'provider' && hasProviderProfile;

    if (type === 'Conversation' && id) {
      return `${messagesBasePath}/${id}`;
    }
    if (type === 'ServiceRequest' || type === 'RequestOffer') {
      if (isAdmin && n.eventType?.endsWith('Admin')) return '/admin';
      if (n.eventType === 'NewRequestOpportunity' || isProviderContext) return '/provider/requests';
      return '/customer/requests';
    }
    if (type === 'Inspection') {
      return isProviderContext ? '/provider/jobs' : '/customer/jobs';
    }
    if (type === 'Job') {
      if (isAdmin && n.eventType?.endsWith('Admin')) return '/admin';
      if (isProviderContext || n.eventType === 'OfferAccepted') return '/provider/jobs';
      return '/customer/jobs';
    }
    if (type === 'Review') {
      if (isAdmin) return '/admin/reviews';
      return hasProviderProfile ? '/provider/dashboard' : '/customer/dashboard';
    }
    if (type === 'User') {
      return isAdmin ? '/admin/users' : '/customer/dashboard';
    }
    return isAdmin ? '/admin' : isProviderContext ? '/provider/dashboard' : '/customer/dashboard';
  };

  const handleOpenNotification = async (n) => {
    if (!n.isRead) {
      try {
        await notificationsApi.markAsRead(n.notificationId);
        setItems((prev) =>
          prev.map((item) =>
            item.notificationId === n.notificationId
              ? { ...item, isRead: true, readAtUtc: new Date().toISOString() }
              : item
          )
        );
        setUnreadNotifications((prev) => Math.max(0, prev - 1));
      } catch {
        // ignore mark-read failure before navigation
      }
    }
    navigate(resolveDestination(n));
  };

  const handleMarkRead = async (e, id) => {
    e.stopPropagation();
    setBusyId(id);
    try {
      await notificationsApi.markAsRead(id);
      setItems((prev) =>
        prev.map((item) =>
          item.notificationId === id
            ? { ...item, isRead: true, readAtUtc: new Date().toISOString() }
            : item
        )
      );
      await refreshUnreadCounts();
    } catch (err) {
      setError(err);
    } finally {
      setBusyId(null);
    }
  };

  const handleDelete = async (e, id) => {
    e.stopPropagation();
    setError(null);
    setBusyId(id);
    try {
      await notificationsApi.deleteNotification(id);
      setItems((prev) => prev.filter((item) => item.notificationId !== id));
      setTotalCount((prev) => Math.max(0, prev - 1));
      await refreshUnreadCounts();
    } catch (err) {
      setError(err);
    } finally {
      setBusyId(null);
    }
  };

  const handleMarkAllRead = async () => {
    setError(null);
    try {
      await notificationsApi.markAllAsRead(apiRole);
      setItems((prev) => prev.map((n) => ({ ...n, isRead: true, readAtUtc: n.readAtUtc || new Date().toISOString() })));
      setUnreadNotifications(0);
    } catch (err) {
      setError(err);
    }
  };

  const handleClearAll = async () => {
    if (items.length === 0 && totalCount === 0) return;
    const label = apiRole === 'provider' ? 'provider' : apiRole === 'customer' ? 'customer' : '';
    const confirmed = window.confirm(
      `Clear all ${label ? `${label} ` : ''}notifications? This permanently deletes notifications in this view.`
    );
    if (!confirmed) return;

    setError(null);
    setBusyId('clear-all');
    try {
      await notificationsApi.clearAll(apiRole);
      setItems([]);
      setTotalCount(0);
      setPage(1);
      setUnreadNotifications(0);
      await refreshUnreadCounts();
    } catch (err) {
      setError(err);
    } finally {
      setBusyId(null);
    }
  };

  const hasMore = items.length < totalCount;

  return (
    <div className="av-page-enter">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>
            Notifications
          </h1>
          <p className="text-muted small mb-0">
            Real-time updates for your requests, offers, jobs, messages, and account activity.
          </p>
        </div>
        <div className="d-flex flex-wrap align-items-center gap-2">
          <button
            type="button"
            onClick={handleMarkAllRead}
            className="av-btn av-btn-outline av-btn-press btn-sm px-3 py-2"
            disabled={items.length === 0 || items.every((i) => i.isRead)}
          >
            Mark all as read
          </button>
          <button
            type="button"
            onClick={handleClearAll}
            className="av-btn av-btn-outline av-btn-press btn-sm px-3 py-2"
            style={{ color: 'var(--av-danger)', borderColor: 'rgba(180, 35, 24, 0.35)' }}
            disabled={(items.length === 0 && totalCount === 0) || busyId === 'clear-all'}
          >
            {busyId === 'clear-all' ? 'Clearing...' : 'Clear all'}
          </button>
        </div>
      </div>

      <div className="av-card p-3 mb-4 d-flex flex-wrap align-items-center justify-content-between gap-3">
        <div className="d-flex align-items-center gap-2">
          <button
            type="button"
            className={`av-btn btn-sm py-1 px-3 ${!unreadOnly ? 'av-btn-aubergine' : 'av-btn-outline'}`}
            onClick={() => {
              setPage(1);
              setUnreadOnly(false);
            }}
          >
            All ({totalCount})
          </button>
          <button
            type="button"
            className={`av-btn btn-sm py-1 px-3 ${unreadOnly ? 'av-btn-aubergine' : 'av-btn-outline'}`}
            onClick={() => {
              setPage(1);
              setUnreadOnly(true);
            }}
          >
            Unread only
          </button>
        </div>

        <select
          className="form-select form-select-sm av-select"
          style={{ width: 'auto', minWidth: 210 }}
          value={eventTypeFilter}
          onChange={(e) => {
            setPage(1);
            setEventTypeFilter(e.target.value);
          }}
          aria-label="Filter notifications by event type"
        >
          <option value="">All event types</option>
          {(apiRole === 'provider' || !apiRole) && (
            <option value="NewRequestOpportunity">New request opportunities</option>
          )}
          {(apiRole === 'customer' || !apiRole) && (
            <option value="OfferReceived">New offers</option>
          )}
          <option value="CounterOfferReceived">Counter-offers</option>
          <option value="OfferAccepted">Accepted offers</option>
          {(apiRole === 'customer' || !apiRole) && (
            <option value="JobStarted">Job started</option>
          )}
          <option value="JobCompleted">Job completed</option>
          <option value="NewMessage">New messages</option>
          {(apiRole === 'provider' || !apiRole) && (
            <option value="ReviewReceived">Reviews</option>
          )}
          {!apiRole && (
            <option value="ConversationReported">Moderation reports</option>
          )}
        </select>
      </div>

      <ErrorBanner error={error} onRetry={() => loadNotifications(1, false)} />

      {loading && items.length === 0 ? (
        <LoadingState message="Loading notifications..." />
      ) : items.length === 0 ? (
        <EmptyState
          title={unreadOnly ? 'No unread notifications' : 'No notifications yet'}
          description="When requests, offers, jobs, or messages update, they will appear here."
        />
      ) : (
        <div className="d-flex flex-column gap-2">
          {items.map((n) => {
            const meta = EVENT_BADGE_MAP[n.eventType] || { label: n.eventType, cls: 'av-badge-neutral' };
            return (
              <div
                key={n.notificationId}
                role="button"
                tabIndex={0}
                onClick={() => handleOpenNotification(n)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    handleOpenNotification(n);
                  }
                }}
                className="av-card p-3 d-flex flex-column flex-md-row align-items-md-center justify-content-between gap-3"
                style={{
                  cursor: 'pointer',
                  borderLeft: n.isRead ? '3px solid transparent' : '3px solid var(--av-aubergine)',
                  backgroundColor: n.isRead ? 'var(--av-surface)' : 'var(--av-cream-alt)',
                }}
              >
                <div className="d-flex flex-column gap-1">
                  <div className="d-flex align-items-center gap-2 flex-wrap">
                    {!n.isRead && (
                      <span
                        title="Unread"
                        style={{
                          width: 8,
                          height: 8,
                          borderRadius: '50%',
                          backgroundColor: 'var(--av-coral)',
                          display: 'inline-block',
                        }}
                      />
                    )}
                    <span className={`av-badge ${meta.cls}`}>{meta.label}</span>
                    <strong style={{ fontSize: '0.96rem' }}>{n.title}</strong>
                    {n.relatedEntityType && n.relatedEntityId ? (
                      <span className="text-muted small">
                        ({n.relatedEntityType} #{n.relatedEntityId})
                      </span>
                    ) : null}
                  </div>
                  <p className="mb-0 small text-muted">{n.description}</p>
                  <span className="text-muted" style={{ fontSize: '0.78rem' }}>
                    {formatDateTimePkt(n.createdAtUtc)}
                  </span>
                </div>

                <div className="d-flex align-items-center gap-2 flex-shrink-0">
                  {!n.isRead && (
                    <button
                      type="button"
                      className="av-btn av-btn-outline py-1 px-2"
                      style={{ fontSize: '0.8rem' }}
                      disabled={busyId === n.notificationId}
                      onClick={(e) => handleMarkRead(e, n.notificationId)}
                    >
                      Mark read
                    </button>
                  )}
                  <button
                    type="button"
                    className="av-btn av-btn-outline py-1 px-2"
                    style={{ fontSize: '0.8rem', color: 'var(--av-danger)' }}
                    disabled={busyId === n.notificationId}
                    onClick={(e) => handleDelete(e, n.notificationId)}
                  >
                    Delete
                  </button>
                </div>
              </div>
            );
          })}

          {hasMore && (
            <div className="text-center mt-3">
              <button
                type="button"
                className="av-btn av-btn-outline px-4"
                disabled={loading}
                onClick={() => {
                  const next = page + 1;
                  setPage(next);
                  loadNotifications(next, true);
                }}
              >
                {loading ? 'Loading...' : 'Load more'}
              </button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
