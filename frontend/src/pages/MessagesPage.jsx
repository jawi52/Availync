import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { messagingApi } from '../services/messagingApi.js';
import { formatDateTimePkt, getInitials } from '../utils/formatters.js';

export default function MessagesPage({ workspaceMode = null }) {
  const { conversationId: paramConvId } = useParams();
  const activeConversationId = paramConvId ? Number(paramConvId) : null;
  const navigate = useNavigate();
  const location = useLocation();
  const resolvedMode =
    workspaceMode ||
    (location.pathname.startsWith('/provider/messages')
      ? 'provider'
      : location.pathname.startsWith('/customer/messages')
        ? 'customer'
        : null);
  const messagesBasePath =
    resolvedMode === 'provider'
      ? '/provider/messages'
      : resolvedMode === 'customer'
        ? '/customer/messages'
        : '/messages';
  const { user } = useAuth();
  const {
    subscribeMessages,
    subscribeReadReceipts,
    subscribeConversationCleared,
    refreshUnreadCounts,
  } = useRealtime();

  const [conversations, setConversations] = useState([]);
  const [selectedConv, setSelectedConv] = useState(null);
  const [messages, setMessages] = useState([]);
  const [loadingList, setLoadingList] = useState(true);
  const [loadingMessages, setLoadingMessages] = useState(false);
  const [sending, setSending] = useState(false);
  const [draft, setDraft] = useState('');
  const [error, setError] = useState(null);
  const [chatError, setChatError] = useState(null);
  const [clearedNotice, setClearedNotice] = useState(null);

  const [showReport, setShowReport] = useState(false);
  const [reportReason, setReportReason] = useState('');
  const [reportMsg, setReportMsg] = useState(null);
  const [convFilter, setConvFilter] = useState('');

  const messagesEndRef = useRef(null);
  const threadSeqRef = useRef(0);

  const apiRole = resolvedMode || '';
  const currentUserId = user?.id != null ? Number(user.id) : null;

  const loadConversations = useCallback(async () => {
    setLoadingList(true);
    setError(null);
    setConversations([]);
    try {
      const res = await messagingApi.getConversations(1, 50, apiRole);
      const rawItems = res?.items || [];
      const scopedItems =
        !apiRole || currentUserId == null
          ? rawItems
          : rawItems.filter((c) =>
              apiRole === 'provider'
                ? Number(c.providerUserId) === currentUserId
                : Number(c.customerUserId) === currentUserId
            );
      setConversations(scopedItems);
    } catch (err) {
      setError(err);
    } finally {
      setLoadingList(false);
    }
  }, [apiRole, currentUserId]);

  useEffect(() => {
    const id = setTimeout(() => {
      loadConversations();
    }, 0);
    return () => clearTimeout(id);
  }, [loadConversations]);

  const loadThread = useCallback(
    async (convId) => {
      const seq = ++threadSeqRef.current;
      if (!convId) {
        setSelectedConv(null);
        setMessages([]);
        setClearedNotice(null);
        return;
      }

      setLoadingMessages(true);
      setChatError(null);
      setClearedNotice(null);
      try {
        const [conv, msgRes] = await Promise.all([
          messagingApi.getConversation(convId),
          messagingApi.getMessages(convId, 1, 50).catch((err) => {
            if (err?.status === 410) return { __cleared: true };
            throw err;
          }),
        ]);

        if (seq !== threadSeqRef.current) return;
        if (
          apiRole &&
          currentUserId != null &&
          conv &&
          ((apiRole === 'provider' && Number(conv.providerUserId) !== currentUserId) ||
            (apiRole === 'customer' && Number(conv.customerUserId) !== currentUserId))
        ) {
          setSelectedConv(null);
          setMessages([]);
          setChatError(
            apiRole === 'provider'
              ? 'This conversation belongs to your Customer account. Switch to Customer Messages to view it.'
              : 'This conversation belongs to your Provider account. Switch to Provider Messages to view it.'
          );
          return;
        }
        setSelectedConv(conv);

        if (conv?.status === 'Cleared' || msgRes?.__cleared) {
          setMessages([]);
          setClearedNotice('This conversation was cleared after the job was completed.');
          return;
        }

        setMessages(msgRes?.items || []);

        await messagingApi.markRead(convId).catch(() => null);
        if (seq !== threadSeqRef.current) return;
        setConversations((prev) =>
          prev.map((c) => (c.conversationId === convId ? { ...c, unreadCount: 0 } : c))
        );
        await refreshUnreadCounts();
      } catch (err) {
        if (seq !== threadSeqRef.current) return;
        if (err?.status === 410) {
          setMessages([]);
          setClearedNotice('This conversation was cleared after the job was completed.');
        } else {
          setChatError(err);
        }
      } finally {
        if (seq === threadSeqRef.current) {
          setLoadingMessages(false);
        }
      }
    },
    [refreshUnreadCounts, apiRole, currentUserId]
  );

  useEffect(() => {
    const id = setTimeout(() => {
      loadThread(activeConversationId);
    }, 0);
    return () => clearTimeout(id);
  }, [activeConversationId, loadThread]);

  useEffect(() => {
    messagesEndRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages.length]);

  useEffect(() => {
    const unsubMsg = subscribeMessages((incoming) => {
      if (!incoming) return;
      const convId = incoming.conversationId;

      setConversations((prev) => {
        const exists = prev.some((c) => c.conversationId === convId);
        if (!exists) {
          loadConversations();
          return prev;
        }
        return prev
          .map((c) => {
            if (c.conversationId !== convId) return c;
            const isActiveThread = convId === activeConversationId;
            return {
              ...c,
              lastMessagePreview: incoming.messageContent,
              lastMessageAtUtc: incoming.createdAtUtc,
              unreadCount:
                isActiveThread || incoming.senderUserId === user?.id
                  ? c.unreadCount
                  : (c.unreadCount || 0) + 1,
            };
          })
          .sort((a, b) => new Date(b.lastMessageAtUtc || b.updatedAtUtc) - new Date(a.lastMessageAtUtc || a.updatedAtUtc));
      });

      if (convId === activeConversationId) {
        setMessages((prev) => {
          if (prev.some((m) => m.messageId === incoming.messageId)) return prev;
          return [...prev, incoming];
        });
        if (incoming.senderUserId !== user?.id) {
          messagingApi.markRead(convId).then(() => refreshUnreadCounts()).catch(() => {});
        }
      }
    });

    const unsubRead = subscribeReadReceipts((payload) => {
      if (!payload || payload.conversationId !== activeConversationId) return;
      if (payload.readByUserId !== user?.id) {
        setMessages((prev) =>
          prev.map((m) =>
            m.senderUserId === user?.id && !m.readAtUtc
              ? { ...m, readAtUtc: payload.readAtUtc }
              : m
          )
        );
      }
    });

    const unsubCleared = subscribeConversationCleared((payload) => {
      if (!payload) return;
      setConversations((prev) => prev.filter((c) => c.conversationId !== payload.conversationId));
      if (payload.conversationId === activeConversationId) {
        setMessages([]);
        setSelectedConv((prev) => (prev ? { ...prev, status: 'Cleared', clearedAtUtc: payload.clearedAtUtc } : prev));
        setClearedNotice('This conversation was cleared because the job has been completed.');
      }
    });

    return () => {
      unsubMsg();
      unsubRead();
      unsubCleared();
    };
  }, [
    activeConversationId,
    user?.id,
    subscribeMessages,
    subscribeReadReceipts,
    subscribeConversationCleared,
    loadConversations,
    refreshUnreadCounts,
  ]);

  const handleSend = async (e) => {
    e.preventDefault();
    if (!activeConversationId || !draft.trim() || sending || clearedNotice) return;

    setSending(true);
    setChatError(null);
    try {
      const sent = await messagingApi.sendMessage(activeConversationId, draft.trim());
      setDraft('');
      setMessages((prev) => {
        if (prev.some((m) => m.messageId === sent.messageId)) return prev;
        return [...prev, sent];
      });
      setConversations((prev) =>
        prev.map((c) =>
          c.conversationId === activeConversationId
            ? { ...c, lastMessagePreview: sent.messageContent, lastMessageAtUtc: sent.createdAtUtc }
            : c
        )
      );
    } catch (err) {
      if (err?.status === 410) {
        setMessages([]);
        setClearedNotice('This conversation was cleared after the job was completed.');
      } else {
        setChatError(err);
      }
    } finally {
      setSending(false);
    }
  };

  const handleReport = async (e) => {
    e.preventDefault();
    if (!activeConversationId || !reportReason.trim()) return;
    setChatError(null);
    try {
      await messagingApi.reportConversation(activeConversationId, reportReason.trim());
      setReportReason('');
      setShowReport(false);
      setReportMsg('Report submitted for moderation review.');
    } catch (err) {
      setChatError(err);
    }
  };

  const getOtherParticipant = (conv) => {
    if (!conv) return 'Participant';
    return conv.customerUserId === user?.id ? conv.providerName : conv.customerName;
  };

  const scopedConversations = conversations.filter((c) => {
    if (!user?.id || !resolvedMode) return true;
    if (resolvedMode === 'customer') return c.customerUserId === user.id;
    if (resolvedMode === 'provider') return c.providerUserId === user.id;
    return true;
  });

  const filteredConversations = scopedConversations.filter((c) => {
    if (!convFilter.trim()) return true;
    const q = convFilter.toLowerCase();
    const other = (getOtherParticipant(c) || '').toLowerCase();
    const svc = (c.serviceTitle || '').toLowerCase();
    return other.includes(q) || svc.includes(q);
  });

  return (
    <div className="av-page-enter">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 mb-3">
        <div className="d-flex align-items-center gap-2 flex-wrap">
          <h1 className="av-serif-heading h2 mb-0" style={{ color: 'var(--av-dark)' }}>
            {resolvedMode === 'provider'
              ? 'Provider Messages'
              : resolvedMode === 'customer'
                ? 'Customer Messages'
                : 'Messages'}
          </h1>
        </div>
        <span className="small text-muted">
          Chats clear automatically once a job is completed
        </span>
      </div>

      <ErrorBanner error={error} onRetry={loadConversations} />

      {/* Unified Split-Pane Messaging Shell */}
      <div
        className="bg-white border rounded-4 overflow-hidden d-flex av-messages-shell"
        style={{
          borderColor: 'var(--av-border-strong)',
          boxShadow: 'var(--av-shadow-md)',
          height: 'min(calc(100svh - 190px), 760px)',
          minHeight: '380px',
        }}
      >
        {/* Left Pane: Thread List */}
        <aside
          className={`d-flex flex-column border-end av-messages-sidebar ${
            activeConversationId ? 'd-none d-lg-flex' : 'd-flex w-100'
          }`}
          style={{
            backgroundColor: '#F8FBF9',
            borderColor: 'var(--av-border)',
          }}
        >
          <div className="p-3 border-bottom" style={{ borderColor: 'var(--av-border)' }}>
            <div className="d-flex align-items-center justify-content-between mb-2">
              <span className="fw-bold small text-uppercase" style={{ letterSpacing: '0.06em', color: 'var(--av-muted)', fontSize: '0.7rem' }}>
                Inbox
              </span>
              <span
                className="badge rounded-pill px-2"
                style={{ backgroundColor: 'var(--av-aubergine-soft)', color: 'var(--av-aubergine)', fontSize: '0.72rem' }}
              >
                {scopedConversations.length}
              </span>
            </div>
            <input
              type="search"
              className="av-input av-input-pill py-1 bg-white"
              style={{ fontSize: '0.84rem', height: 36 }}
              placeholder="Search chats..."
              value={convFilter}
              onChange={(e) => setConvFilter(e.target.value)}
              aria-label="Filter conversations"
            />
          </div>

          <div className="flex-grow-1 overflow-auto p-2 d-flex flex-column gap-1">
            {loadingList ? (
              <div className="p-3">
                <LoadingState message="Loading chats..." />
              </div>
            ) : filteredConversations.length === 0 ? (
              <div className="p-3 my-auto">
                <EmptyState
                  title={scopedConversations.length === 0 ? 'No active chats' : 'No matching chats'}
                  description={
                    scopedConversations.length === 0
                      ? 'Chats open automatically when an offer is sent on a request.'
                      : 'Try another search term.'
                  }
                />
              </div>
            ) : (
              filteredConversations.map((c) => {
                const otherName = getOtherParticipant(c);
                const isSelected = c.conversationId === activeConversationId;
                return (
                  <button
                    key={c.conversationId}
                    type="button"
                    onClick={() => navigate(`${messagesBasePath}/${c.conversationId}`)}
                    className="text-start border-0 rounded-3 p-3 w-100 d-flex align-items-start gap-3"
                    style={{
                      backgroundColor: isSelected ? 'var(--av-aubergine-soft)' : 'transparent',
                      cursor: 'pointer',
                      transition: 'background-color 140ms ease',
                    }}
                  >
                    <span
                      className="av-avatar flex-shrink-0"
                      style={{
                        width: 40,
                        height: 40,
                        fontSize: '0.84rem',
                        backgroundColor: isSelected ? 'var(--av-aubergine)' : '#2B5B4D',
                      }}
                    >
                      {getInitials(otherName)}
                    </span>

                    <div className="flex-grow-1 min-w-0">
                      <div className="d-flex align-items-center justify-content-between gap-2">
                        <strong
                          className="text-truncate"
                          style={{
                            fontSize: '0.9rem',
                            color: isSelected ? 'var(--av-aubergine)' : 'var(--av-dark)',
                          }}
                        >
                          {otherName}
                        </strong>
                        <span className="text-muted flex-shrink-0" style={{ fontSize: '0.7rem' }}>
                          {formatDateTimePkt(c.lastMessageAtUtc || c.updatedAtUtc).split(',')[0]}
                        </span>
                      </div>

                      <div className="text-truncate mb-1" style={{ fontSize: '0.74rem', color: 'var(--av-aubergine)' }}>
                        {c.serviceTitle}
                      </div>

                      <div className="d-flex align-items-center justify-content-between gap-2">
                        <span className="small text-truncate text-muted" style={{ fontSize: '0.78rem' }}>
                          {c.lastMessagePreview || 'No messages yet'}
                        </span>
                        {c.unreadCount > 0 && (
                          <span
                            className="rounded-pill px-2 fw-bold flex-shrink-0"
                            style={{
                              backgroundColor: 'var(--av-coral)',
                              color: '#ffffff',
                              fontSize: '0.68rem',
                              lineHeight: 1.5,
                            }}
                          >
                            {c.unreadCount}
                          </span>
                        )}
                      </div>
                    </div>
                  </button>
                );
              })
            )}
          </div>
        </aside>

        {/* Right Pane: Active Thread */}
        <section
          className={`flex-grow-1 flex-column bg-white min-w-0 ${
            !activeConversationId ? 'd-none d-lg-flex' : 'd-flex'
          }`}
        >
          {!activeConversationId ? (
            <div className="m-auto text-center p-5" style={{ maxWidth: 380 }}>
              <div
                className="rounded-circle d-inline-flex align-items-center justify-content-center mb-3"
                style={{
                  width: 56,
                  height: 56,
                  backgroundColor: 'var(--av-aubergine-soft)',
                  color: 'var(--av-aubergine)',
                }}
              >
                <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
                </svg>
              </div>
              <h2 className="h6 fw-bold mb-1" style={{ color: 'var(--av-dark)' }}>
                Select a conversation
              </h2>
              <p className="small text-muted mb-0">
                Pick a thread on the left to coordinate arrival, access, and service details.
              </p>
            </div>
          ) : (
            <>
              {/* Thread Top Bar */}
              <div
                className="px-3 px-md-4 py-3 border-bottom d-flex flex-wrap align-items-center justify-content-between gap-2 bg-white"
                style={{ borderColor: 'var(--av-border)' }}
              >
                <div className="d-flex align-items-center gap-2 gap-md-3 min-w-0 flex-grow-1">
                  <Link
                    to={messagesBasePath}
                    className="av-btn av-btn-outline py-1 px-2 d-lg-none flex-shrink-0"
                    style={{ fontSize: '0.8rem' }}
                  >
                    Back
                  </Link>
                  <span className="av-avatar flex-shrink-0" style={{ width: 38, height: 38, fontSize: '0.82rem' }}>
                    {getInitials(getOtherParticipant(selectedConv))}
                  </span>
                  <div className="min-w-0 flex-grow-1">
                    <strong className="d-block text-truncate" style={{ color: 'var(--av-dark)', fontSize: '0.95rem' }}>
                      {getOtherParticipant(selectedConv)}
                    </strong>
                    {selectedConv && (
                      <div className="d-flex flex-wrap align-items-center gap-1 gap-md-2 small text-muted" style={{ fontSize: '0.76rem' }}>
                        <span className="text-truncate" style={{ maxWidth: 220 }}>{selectedConv.serviceTitle}</span>
                        <span className="d-none d-sm-inline">&middot;</span>
                        <span className="av-tag av-tag-aubergine py-0 px-2" style={{ fontSize: '0.68rem' }}>
                          {selectedConv.jobId
                            ? `Job #${selectedConv.jobId} · ${selectedConv.jobStatus}`
                            : `Request #${selectedConv.requestId} · ${selectedConv.requestStatus}`}
                        </span>
                      </div>
                    )}
                  </div>
                </div>

                <button
                  type="button"
                  className="av-btn av-btn-ghost btn-sm px-2 text-muted flex-shrink-0"
                  style={{ fontSize: '0.8rem' }}
                  onClick={() => setShowReport((v) => !v)}
                >
                  Report
                </button>
              </div>

              {reportMsg && (
                <div className="alert alert-success py-2 px-3 px-md-4 rounded-0 border-0 small mb-0">{reportMsg}</div>
              )}

              {showReport && (
                <form
                  onSubmit={handleReport}
                  className="px-3 px-md-4 py-2 border-bottom bg-light"
                  style={{ borderColor: 'var(--av-border)' }}
                >
                  <div className="d-flex flex-wrap gap-2 align-items-center">
                    <input
                      type="text"
                      className="av-input py-1 flex-grow-1"
                      style={{ minWidth: 180 }}
                      placeholder="Describe the issue (max 500 chars)..."
                      maxLength={500}
                      value={reportReason}
                      onChange={(e) => setReportReason(e.target.value)}
                      required
                    />
                    <button type="submit" className="av-btn av-btn-aubergine btn-sm px-3">
                      Submit
                    </button>
                    <button
                      type="button"
                      onClick={() => setShowReport(false)}
                      className="av-btn av-btn-ghost btn-sm px-2"
                    >
                      Cancel
                    </button>
                  </div>
                </form>
              )}

              <ErrorBanner error={chatError} onRetry={() => loadThread(activeConversationId)} />

              {clearedNotice ? (
                <div className="m-auto text-center p-4">
                  <div className="av-badge av-badge-success mb-2">Job Completed</div>
                  <h3 className="h6 fw-bold mb-1">Conversation Cleared</h3>
                  <p className="small text-muted mb-0">{clearedNotice}</p>
                </div>
              ) : loadingMessages ? (
                <div className="m-auto">
                  <LoadingState message="Loading messages..." />
                </div>
              ) : (
                <>
                  {/* Messages Canvas */}
                  <div
                    className="flex-grow-1 overflow-auto p-4 d-flex flex-column gap-2"
                    style={{ backgroundColor: '#F6FAF8' }}
                  >
                    {messages.length === 0 ? (
                      <div className="m-auto text-center text-muted small py-4">
                        No messages yet. Say hello to coordinate your service.
                      </div>
                    ) : (
                      messages.map((m) => {
                        const isMine = m.senderUserId === user?.id;
                        return (
                          <div
                            key={m.messageId}
                            className={`d-flex flex-column ${isMine ? 'align-items-end' : 'align-items-start'}`}
                          >
                            <div
                              className="px-3 py-2"
                              style={{
                                maxWidth: '72%',
                                borderRadius: isMine ? '18px 18px 4px 18px' : '18px 18px 18px 4px',
                                backgroundColor: isMine ? 'var(--av-aubergine)' : '#ffffff',
                                color: isMine ? '#ffffff' : 'var(--av-dark)',
                                border: isMine ? 'none' : '1px solid var(--av-border)',
                                boxShadow: '0 1px 4px rgba(23, 58, 48, 0.05)',
                              }}
                            >
                              <div style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-word', fontSize: '0.9rem', lineHeight: 1.45 }}>
                                {m.messageContent}
                              </div>
                            </div>
                            <div className="text-muted mt-1 px-1" style={{ fontSize: '0.68rem' }}>
                              {formatDateTimePkt(m.createdAtUtc)}
                              {isMine && (
                                <span className="ms-1 fw-semibold" style={{ color: m.readAtUtc ? 'var(--av-coral)' : undefined }}>
                                  {m.readAtUtc ? '· Read' : m.deliveredAtUtc ? '· Delivered' : '· Sent'}
                                </span>
                              )}
                            </div>
                          </div>
                        );
                      })
                    )}
                    <div ref={messagesEndRef} />
                  </div>

                  {/* Pill Composer */}
                  <div className="p-2 p-sm-3 border-top bg-white" style={{ borderColor: 'var(--av-border)' }}>
                    <form onSubmit={handleSend} className="d-flex align-items-center gap-2 min-w-0">
                      <input
                        type="text"
                        className="av-input av-input-pill flex-grow-1 min-w-0"
                        style={{ backgroundColor: '#F8FBF9' }}
                        placeholder="Write a message..."
                        maxLength={2000}
                        value={draft}
                        onChange={(e) => setDraft(e.target.value)}
                        disabled={sending || Boolean(clearedNotice)}
                        aria-label="Message input"
                      />
                      <button
                        type="submit"
                        className="av-btn av-btn-aubergine av-btn-press px-3 px-sm-4 d-inline-flex align-items-center gap-1 flex-shrink-0"
                        style={{ height: 42 }}
                        disabled={sending || !draft.trim() || Boolean(clearedNotice)}
                      >
                        <span className="d-none d-sm-inline">{sending ? 'Sending...' : 'Send'}</span>
                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                          <line x1="22" y1="2" x2="11" y2="13" />
                          <polygon points="22 2 15 22 11 13 2 9 22 2" />
                        </svg>
                      </button>
                    </form>
                  </div>
                </>
              )}
            </>
          )}
        </section>
      </div>
    </div>
  );
}
