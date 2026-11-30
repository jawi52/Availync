import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { useAuth } from '../context/AuthContext.jsx';
import { useRealtime } from '../context/RealtimeContext.jsx';
import { messagingApi } from '../services/messagingApi.js';
import { formatDateTimePkt, getInitials } from '../utils/formatters.js';

export default function MessagesPage() {
  const { conversationId: paramConvId } = useParams();
  const activeConversationId = paramConvId ? Number(paramConvId) : null;
  const navigate = useNavigate();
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

  const messagesEndRef = useRef(null);

  const loadConversations = useCallback(async () => {
    setLoadingList(true);
    setError(null);
    try {
      const res = await messagingApi.getConversations(1, 50);
      setConversations(res?.items || []);
    } catch (err) {
      setError(err);
    } finally {
      setLoadingList(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      loadConversations();
    }, 0);
    return () => clearTimeout(id);
  }, [loadConversations]);

  const loadThread = useCallback(
    async (convId) => {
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
        const conv = await messagingApi.getConversation(convId);
        setSelectedConv(conv);

        if (conv?.status === 'Cleared') {
          setMessages([]);
          setClearedNotice('This conversation was cleared after the job was completed.');
          return;
        }

        const msgRes = await messagingApi.getMessages(convId, 1, 50);
        setMessages(msgRes?.items || []);

        await messagingApi.markRead(convId).catch(() => null);
        setConversations((prev) =>
          prev.map((c) => (c.conversationId === convId ? { ...c, unreadCount: 0 } : c))
        );
        await refreshUnreadCounts();
      } catch (err) {
        if (err?.status === 410) {
          setMessages([]);
          setClearedNotice('This conversation was cleared after the job was completed.');
        } else {
          setChatError(err);
        }
      } finally {
        setLoadingMessages(false);
      }
    },
    [refreshUnreadCounts]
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

  return (
    <div>
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-3">
        <div>
          <h1 className="h3 fw-bold mb-1">Messages</h1>
          <p className="text-muted small mb-0">
            Coordinate arrival, access, and service details. Conversations clear automatically when a job completes.
          </p>
        </div>
      </div>

      <ErrorBanner error={error} onRetry={loadConversations} />

      <div className="row g-3">
        <div className={`col-12 col-lg-4 ${activeConversationId ? 'd-none d-lg-block' : ''}`}>
          <div className="av-card p-3" style={{ minHeight: 460 }}>
            <h2 className="h6 fw-bold mb-3">Active conversations</h2>

            {loadingList ? (
              <LoadingState message="Loading conversations..." />
            ) : conversations.length === 0 ? (
              <EmptyState
                title="No active chats"
                description="Conversations open automatically when a provider submits an offer on a service request."
              />
            ) : (
              <div className="d-flex flex-column gap-2">
                {conversations.map((c) => {
                  const otherName = getOtherParticipant(c);
                  const isSelected = c.conversationId === activeConversationId;
                  return (
                    <button
                      key={c.conversationId}
                      type="button"
                      onClick={() => navigate(`/messages/${c.conversationId}`)}
                      className="text-start border rounded-3 p-3 w-100"
                      style={{
                        backgroundColor: isSelected ? 'var(--av-aubergine-soft)' : 'var(--av-surface)',
                        borderColor: isSelected ? 'var(--av-aubergine)' : 'var(--av-border)',
                        cursor: 'pointer',
                      }}
                    >
                      <div className="d-flex align-items-center justify-content-between gap-2 mb-1">
                        <div className="d-flex align-items-center gap-2">
                          <span className="av-avatar" style={{ width: 30, height: 30, fontSize: '0.75rem' }}>
                            {getInitials(otherName)}
                          </span>
                          <strong style={{ fontSize: '0.92rem' }}>{otherName}</strong>
                        </div>
                        {c.unreadCount > 0 && (
                          <span className="av-badge av-badge-coral">{c.unreadCount}</span>
                        )}
                      </div>
                      <div className="small text-muted mb-1">
                        {c.serviceTitle} · {c.jobId ? `Job #${c.jobId}` : `Request #${c.requestId}`}
                      </div>
                      <div className="d-flex align-items-center justify-content-between gap-2">
                        <span className="small text-truncate text-muted" style={{ maxWidth: 190 }}>
                          {c.lastMessagePreview || 'No messages yet'}
                        </span>
                        <span className="text-muted" style={{ fontSize: '0.74rem' }}>
                          {formatDateTimePkt(c.lastMessageAtUtc || c.updatedAtUtc)}
                        </span>
                      </div>
                    </button>
                  );
                })}
              </div>
            )}
          </div>
        </div>

        <div className={`col-12 col-lg-8 ${!activeConversationId ? 'd-none d-lg-block' : ''}`}>
          <div className="av-card p-3 d-flex flex-column" style={{ minHeight: 520, maxHeight: '75vh' }}>
            {!activeConversationId ? (
              <div className="m-auto text-center p-4">
                <EmptyState
                  title="Select a conversation"
                  description="Choose an active conversation from the left to view messages and coordinate service details."
                />
              </div>
            ) : (
              <>
                <div className="d-flex flex-wrap align-items-center justify-content-between gap-2 pb-3 mb-2 border-bottom">
                  <div className="d-flex align-items-center gap-2">
                    <Link
                      to="/messages"
                      className="av-btn av-btn-outline py-1 px-2 d-lg-none"
                      style={{ fontSize: '0.82rem' }}
                    >
                      Back
                    </Link>
                    <div>
                      <strong className="d-block">{getOtherParticipant(selectedConv)}</strong>
                      {selectedConv && (
                        <span className="small text-muted">
                          {selectedConv.serviceTitle} ·{' '}
                          {selectedConv.jobId
                            ? `Job #${selectedConv.jobId} (${selectedConv.jobStatus})`
                            : `Request #${selectedConv.requestId} (${selectedConv.requestStatus})`}
                        </span>
                      )}
                    </div>
                  </div>
                  <button
                    type="button"
                    className="av-btn av-btn-outline py-1 px-2"
                    style={{ fontSize: '0.8rem' }}
                    onClick={() => setShowReport((v) => !v)}
                  >
                    Report
                  </button>
                </div>

                <div
                  className="px-3 py-2 mb-2 rounded-3 small"
                  style={{ backgroundColor: 'var(--av-cream-alt)', color: 'var(--av-muted)' }}
                >
                  Use chat for arrival, access, and service coordination. Price and schedule offers must be sent through the request&apos;s Offer controls.
                </div>

                {reportMsg && (
                  <div className="alert alert-success py-2 px-3 small mb-2">{reportMsg}</div>
                )}

                {showReport && (
                  <form onSubmit={handleReport} className="p-2 mb-2 border rounded-3 bg-light">
                    <label className="form-label small fw-semibold mb-1">Report conversation</label>
                    <div className="d-flex gap-2">
                      <input
                        type="text"
                        className="av-input"
                        placeholder="Describe the issue (max 500 chars)..."
                        maxLength={500}
                        value={reportReason}
                        onChange={(e) => setReportReason(e.target.value)}
                        required
                      />
                      <button type="submit" className="av-btn av-btn-aubergine px-3">
                        Submit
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
                    <div className="flex-grow-1 overflow-auto pe-1 mb-3 d-flex flex-column gap-2">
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
                                className="px-3 py-2 rounded-3"
                                style={{
                                  maxWidth: '78%',
                                  backgroundColor: isMine ? 'var(--av-aubergine)' : 'var(--av-cream-alt)',
                                  color: isMine ? '#ffffff' : 'var(--av-dark)',
                                  border: isMine ? 'none' : '1px solid var(--av-border)',
                                }}
                              >
                                <div className="small fw-semibold mb-1" style={{ opacity: 0.85, fontSize: '0.75rem' }}>
                                  {isMine ? 'You' : m.senderName}
                                </div>
                                <div style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-word', fontSize: '0.92rem' }}>
                                  {m.messageContent}
                                </div>
                              </div>
                              <div className="text-muted mt-1" style={{ fontSize: '0.72rem' }}>
                                {formatDateTimePkt(m.createdAtUtc)}
                                {isMine && (
                                  <span className="ms-2">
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

                    <form onSubmit={handleSend} className="d-flex gap-2 pt-2 border-top">
                      <input
                        type="text"
                        className="av-input flex-grow-1"
                        placeholder="Type a message..."
                        maxLength={2000}
                        value={draft}
                        onChange={(e) => setDraft(e.target.value)}
                        disabled={sending || Boolean(clearedNotice)}
                        aria-label="Message input"
                      />
                      <button
                        type="submit"
                        className="av-btn av-btn-aubergine av-btn-press px-4"
                        disabled={sending || !draft.trim() || Boolean(clearedNotice)}
                      >
                        {sending ? 'Sending...' : 'Send'}
                      </button>
                    </form>
                  </>
                )}
              </>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
