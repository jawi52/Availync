import { useEffect, useMemo, useRef, useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { useAuth } from "../context/AuthContext.jsx";
import { aiApi } from "../services/aiApi.js";
import { formatPkr } from "../utils/formatters.js";

const GUEST_ID_KEY = "availync_ai_guest_id";
const CONV_ID_KEY = "availync_ai_conv_id";
const FAB_POS_KEY = "availync_ai_fab_pos_v1";
const FAB_EDGE_MARGIN = 12;
const DRAG_THRESHOLD_PX = 5;

function getFabSize() {
  return typeof window !== "undefined" && window.innerWidth < 576 ? 48 : 54;
}

function clampFabPosition(pos, fabSize = getFabSize()) {
  if (!pos || typeof window === "undefined") return null;
  const maxX = Math.max(FAB_EDGE_MARGIN, window.innerWidth - fabSize - FAB_EDGE_MARGIN);
  const maxY = Math.max(FAB_EDGE_MARGIN, window.innerHeight - fabSize - FAB_EDGE_MARGIN);
  return {
    x: Math.round(Math.min(Math.max(FAB_EDGE_MARGIN, Number(pos.x)), maxX)),
    y: Math.round(Math.min(Math.max(FAB_EDGE_MARGIN, Number(pos.y)), maxY)),
  };
}

function loadSavedFabPosition() {
  try {
    const raw = localStorage.getItem(FAB_POS_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw);
    if (
      parsed &&
      Number.isFinite(Number(parsed.x)) &&
      Number.isFinite(Number(parsed.y))
    ) {
      return clampFabPosition({ x: Number(parsed.x), y: Number(parsed.y) });
    }
    return null;
  } catch {
    return null;
  }
}

function saveFabPosition(pos) {
  try {
    if (!pos) {
      localStorage.removeItem(FAB_POS_KEY);
    } else {
      localStorage.setItem(FAB_POS_KEY, JSON.stringify({ x: pos.x, y: pos.y }));
    }
  } catch {
    // ignore storage errors
  }
}

let _idSeq = 0;
function nextLocalId(prefix) {
  _idSeq += 1;
  return `${prefix}_${_idSeq}`;
}

function getOrCreateGuestId() {
  try {
    let id = sessionStorage.getItem(GUEST_ID_KEY);
    if (!id) {
      id = `g_${globalThis.crypto?.randomUUID?.() || "browser"}`;
      sessionStorage.setItem(GUEST_ID_KEY, id);
    }
    return id;
  } catch {
    return "guest_browser";
  }
}

const STARTER_PROMPTS = [
  "I need an electrician near Johar Town Lahore under 3000",
  "My washing machine stopped spinning — which category should I pick?",
  "How do provider offers and counteroffers work?",
  "How does Availync rank and match providers?",
];

export default function AvailyncAssistantWidget() {
  const { user } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();

  const [open, setOpen] = useState(false);
  const [messages, setMessages] = useState([]);
  const [input, setInput] = useState("");
  const [sending, setSending] = useState(false);
  const [errorMsg, setErrorMsg] = useState("");
  const [lastFailedText, setLastFailedText] = useState("");
  const [providerMeta, setProviderMeta] = useState(null);
  const [conversationId, setConversationId] = useState(() => {
    try {
      return sessionStorage.getItem(CONV_ID_KEY) || "";
    } catch {
      return "";
    }
  });

  const [fabPos, setFabPos] = useState(() => loadSavedFabPosition());
  const [dragging, setDragging] = useState(false);

  const guestSessionId = useMemo(() => getOrCreateGuestId(), []);
  const endRef = useRef(null);
  const inputRef = useRef(null);
  const fabRef = useRef(null);
  const dragStateRef = useRef({
    active: false,
    moved: false,
    pointerId: null,
    startClientX: 0,
    startClientY: 0,
    originX: 0,
    originY: 0,
  });
  const suppressClickRef = useRef(false);

  // Re-clamp persisted position whenever viewport resizes or rotates
  useEffect(() => {
    const handleResize = () => {
      setFabPos((prev) => {
        if (!prev) return prev;
        const clamped = clampFabPosition(prev);
        if (clamped && (clamped.x !== prev.x || clamped.y !== prev.y)) {
          saveFabPosition(clamped);
          return clamped;
        }
        return prev;
      });
    };
    window.addEventListener("resize", handleResize);
    window.addEventListener("orientationchange", handleResize);
    return () => {
      window.removeEventListener("resize", handleResize);
      window.removeEventListener("orientationchange", handleResize);
    };
  }, []);

  const handleResetPosition = () => {
    setFabPos(null);
    saveFabPosition(null);
  };

  const handleFabPointerDown = (e) => {
    // Ignore non-primary mouse buttons
    if (e.pointerType === "mouse" && e.button !== 0) return;
    if (e.pointerType !== "touch") e.preventDefault();
    const rect = fabRef.current?.getBoundingClientRect();
    if (!rect) return;
    dragStateRef.current = {
      active: true,
      moved: false,
      pointerId: e.pointerId,
      startClientX: e.clientX,
      startClientY: e.clientY,
      originX: rect.left,
      originY: rect.top,
    };
    suppressClickRef.current = false;

    const onMove = (moveEvt) => {
      const ds = dragStateRef.current;
      if (!ds.active || moveEvt.pointerId !== ds.pointerId) return;
      const dx = moveEvt.clientX - ds.startClientX;
      const dy = moveEvt.clientY - ds.startClientY;
      if (!ds.moved && Math.hypot(dx, dy) < DRAG_THRESHOLD_PX) return;
      if (!ds.moved) {
        ds.moved = true;
        suppressClickRef.current = true;
        setDragging(true);
        document.body.classList.add("av-is-dragging-fab");
      }
      const next = clampFabPosition({ x: ds.originX + dx, y: ds.originY + dy });
      if (next) setFabPos(next);
    };

    const finishDrag = (endEvt) => {
      const ds = dragStateRef.current;
      if (!ds.active || (endEvt.pointerId != null && endEvt.pointerId !== ds.pointerId)) return;
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", finishDrag);
      window.removeEventListener("pointercancel", finishDrag);
      const didMove = ds.moved;
      ds.active = false;
      ds.moved = false;
      ds.pointerId = null;
      setDragging(false);
      document.body.classList.remove("av-is-dragging-fab");
      if (didMove) {
        const dx = endEvt.clientX - ds.startClientX;
        const dy = endEvt.clientY - ds.startClientY;
        const finalPos = clampFabPosition({ x: ds.originX + dx, y: ds.originY + dy });
        if (finalPos) {
          setFabPos(finalPos);
          saveFabPosition(finalPos);
        }
      }
    };

    window.addEventListener("pointermove", onMove, { passive: true });
    window.addEventListener("pointerup", finishDrag);
    window.addEventListener("pointercancel", finishDrag);
  };

  const handleFabClick = () => {
    if (suppressClickRef.current) {
      suppressClickRef.current = false;
      return;
    }
    setOpen((v) => !v);
  };

  const handleFabKeyDown = (e) => {
    if (e.altKey && e.key === "Home") {
      e.preventDefault();
      handleResetPosition();
    }
  };

  const fabStyle = fabPos
    ? {
        left: `${fabPos.x}px`,
        top: `${fabPos.y}px`,
        right: "auto",
        bottom: "auto",
      }
    : undefined;

  const panelStyle = useMemo(() => {
    if (!fabPos || typeof window === "undefined" || window.innerWidth < 576) {
      return undefined;
    }
    const fabSize = getFabSize();
    const panelWidth = Math.min(390, window.innerWidth - 24);
    const panelHeight = Math.min(540, window.innerHeight - 168);
    const gap = 12;

    let left = fabPos.x + fabSize - panelWidth;
    if (left < FAB_EDGE_MARGIN) left = fabPos.x;
    left = Math.min(Math.max(FAB_EDGE_MARGIN, left), Math.max(FAB_EDGE_MARGIN, window.innerWidth - panelWidth - FAB_EDGE_MARGIN));

    let top = fabPos.y - panelHeight - gap;
    if (top < FAB_EDGE_MARGIN) {
      top = fabPos.y + fabSize + gap;
    }
    top = Math.min(Math.max(FAB_EDGE_MARGIN, top), Math.max(FAB_EDGE_MARGIN, window.innerHeight - panelHeight - FAB_EDGE_MARGIN));

    return {
      left: `${Math.round(left)}px`,
      top: `${Math.round(top)}px`,
      right: "auto",
      bottom: "auto",
      height: `${Math.round(panelHeight)}px`,
    };
  }, [fabPos]);

  // Reset conversation binding when authenticated user changes so contexts never mix
  const userKey = user?.id ? `u_${user.id}` : "guest";
  const prevUserKeyRef = useRef(userKey);
  useEffect(() => {
    if (prevUserKeyRef.current !== userKey) {
      prevUserKeyRef.current = userKey;
      setMessages([]);
      setConversationId("");
      setProviderMeta(null);
      try {
        sessionStorage.removeItem(CONV_ID_KEY);
      } catch {
        // ignore storage errors
      }
    }
  }, [userKey]);

  useEffect(() => {
    if (open) {
      endRef.current?.scrollIntoView({ behavior: "smooth" });
      setTimeout(() => inputRef.current?.focus(), 60);
    }
  }, [open, messages, sending]);

  useEffect(() => {
    if (!open) return undefined;
    const onKeyDown = (e) => {
      if (e.key === "Escape") setOpen(false);
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [open]);

  const sendMessage = async (rawText) => {
    const text = (rawText ?? input).trim();
    if (!text || sending) return;

    setErrorMsg("");
    setLastFailedText("");
    if (!rawText) setInput("");

    const userMsg = {
      id: nextLocalId("u"),
      role: "user",
      content: text,
      timestamp: new Date().toISOString(),
    };
    setMessages((prev) => [...prev, userMsg]);
    setSending(true);

    try {
      const requestId = nextLocalId("req");
      const res = await aiApi.sendAssistantMessage({
        message: text,
        conversationId: conversationId || null,
        currentRoute: location.pathname,
        guestSessionId,
        requestId,
      });

      if (res?.conversationId) {
        setConversationId(res.conversationId);
        try {
          sessionStorage.setItem(CONV_ID_KEY, res.conversationId);
        } catch {
          // ignore
        }
      }

      setProviderMeta({
        providerUsed: res.providerUsed,
        modelUsed: res.modelUsed,
        fallbackUsed: res.fallbackUsed,
      });

      const topProviders = Array.isArray(res?.attachedSearchResults?.results)
        ? res.attachedSearchResults.results.slice(0, 3)
        : [];

      const botMsg = {
        id: nextLocalId("a"),
        role: "assistant",
        content: res.reply,
        timestamp: res.timestampUtc || new Date().toISOString(),
        providerUsed: res.providerUsed,
        fallbackUsed: res.fallbackUsed,
        suggestedActions: res.suggestedActions || [],
        topProviders,
      };
      setMessages((prev) => [...prev, botMsg]);
    } catch (err) {
      setErrorMsg(
        err?.message || "Unable to reach Availync AI Assistant right now.",
      );
      setLastFailedText(text);
    } finally {
      setSending(false);
    }
  };

  const handleClear = async () => {
    if (conversationId) {
      try {
        await aiApi.clearAssistantConversation(conversationId, guestSessionId);
      } catch {
        // ignore if already cleared
      }
    }
    setMessages([]);
    setConversationId("");
    setProviderMeta(null);
    setErrorMsg("");
    setLastFailedText("");
    try {
      sessionStorage.removeItem(CONV_ID_KEY);
    } catch {
      // ignore
    }
  };

  const handleSubmit = (e) => {
    e.preventDefault();
    sendMessage();
  };

  const handleKeyDown = (e) => {
    if (e.key === "Enter" && !e.shiftKey) {
      e.preventDefault();
      sendMessage();
    }
  };

  const formatTime = (iso) => {
    try {
      return new Date(iso).toLocaleTimeString([], {
        hour: "2-digit",
        minute: "2-digit",
      });
    } catch {
      return "";
    }
  };

  return (
    <>
      {open && (
        <section
          className="av-ai-panel"
          style={panelStyle}
          role="dialog"
          aria-label="Availync AI Assistant"
        >
          <header className="av-ai-panel-header">
            <div className="d-flex align-items-center gap-2 min-w-0">
              <span className="av-ai-avatar" aria-hidden="true">
                <svg
                  width="18"
                  height="18"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2.1"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                >
                  <path d="M12 2a7 7 0 0 1 7 7c0 2.5-1.3 4.7-3.3 5.9L15 21H9l-.7-6.1A7 7 0 0 1 12 2z" />
                  <path d="M9 17h6" />
                </svg>
              </span>
              <div className="min-w-0">
                <div
                  className="fw-bold text-white text-truncate"
                  style={{ fontSize: "0.94rem", lineHeight: 1.2 }}
                >
                  Availync AI Assistant
                </div>
                <div
                  className="text-truncate"
                  style={{
                    fontSize: "0.72rem",
                    color: "rgba(255,255,255,0.75)",
                  }}
                >
                  {providerMeta?.fallbackUsed
                    ? `Fallback (${providerMeta.providerUsed})`
                    : providerMeta?.providerUsed
                      ? `Powered by ${providerMeta.providerUsed}`
                      : "Platform guide & smart discovery"}
                </div>
              </div>
            </div>

            <div className="d-flex align-items-center gap-1">
              {fabPos && (
                <button
                  type="button"
                  onClick={handleResetPosition}
                  className="av-ai-icon-btn"
                  title="Reset assistant position"
                  aria-label="Reset assistant position"
                >
                  <svg
                    width="15"
                    height="15"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth="2"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    aria-hidden="true"
                  >
                    <path d="M3 12a9 9 0 1 0 3-6.7L3 8" />
                    <polyline points="3 3 3 8 8 8" />
                  </svg>
                </button>
              )}
              {messages.length > 0 && (
                <button
                  type="button"
                  onClick={handleClear}
                  className="av-ai-icon-btn"
                  title="Clear conversation"
                  aria-label="Clear conversation"
                >
                  <svg
                    width="16"
                    height="16"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth="2"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    aria-hidden="true"
                  >
                    <polyline points="3 6 5 6 21 6" />
                    <path d="M19 6l-1 14H6L5 6" />
                    <path d="M10 11v6" />
                    <path d="M14 11v6" />
                  </svg>
                </button>
              )}
              <button
                type="button"
                onClick={() => setOpen(false)}
                className="av-ai-icon-btn"
                title="Close assistant"
                aria-label="Close assistant"
              >
                <svg
                  width="18"
                  height="18"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2.2"
                  strokeLinecap="round"
                  aria-hidden="true"
                >
                  <line x1="6" y1="6" x2="18" y2="18" />
                  <line x1="18" y1="6" x2="6" y2="18" />
                </svg>
              </button>
            </div>
          </header>

          <div className="av-ai-messages" role="log" aria-live="polite">
            {messages.length === 0 ? (
              <div className="p-2">
                <div className="av-ai-msg-bot mb-3">
                  <div className="fw-semibold mb-1">
                    Hi
                    {user?.displayName
                      ? `, ${user.displayName.split(" ")[0]}`
                      : ""}
                    !
                  </div>
                  <div className="small">
                    Describe what you need fixed or ask anything about Availync
                    categories, offers, bookings, or availability.
                  </div>
                </div>
                <div
                  className="small fw-semibold text-muted mb-2"
                  style={{ fontSize: "0.74rem" }}
                >
                  Suggested questions
                </div>
                <div className="d-flex flex-column gap-2">
                  {STARTER_PROMPTS.map((prompt) => (
                    <button
                      key={prompt}
                      type="button"
                      onClick={() => sendMessage(prompt)}
                      className="av-ai-suggestion"
                    >
                      {prompt}
                    </button>
                  ))}
                </div>
              </div>
            ) : (
              messages.map((m) => (
                <div
                  key={m.id}
                  className={
                    m.role === "user"
                      ? "d-flex flex-column align-items-end"
                      : "d-flex flex-column align-items-start"
                  }
                >
                  <div
                    className={
                      m.role === "user" ? "av-ai-msg-user" : "av-ai-msg-bot"
                    }
                  >
                    <div style={{ whiteSpace: "pre-wrap" }}>{m.content}</div>

                    {m.topProviders && m.topProviders.length > 0 && (
                      <div
                        className="mt-2 pt-2 border-top d-flex flex-column gap-1"
                        style={{ borderColor: "rgba(19,46,38,0.12)" }}
                      >
                        <div
                          className="fw-bold"
                          style={{
                            fontSize: "0.72rem",
                            color: "var(--av-aubergine)",
                          }}
                        >
                          Top matching pros
                        </div>
                        {m.topProviders.map((hit) => (
                          <button
                            key={hit.provider?.id}
                            type="button"
                            onClick={() =>
                              navigate(`/providers/${hit.provider?.id}`)
                            }
                            className="text-start border rounded-2 px-2 py-1 bg-white d-flex justify-content-between align-items-center gap-2"
                            style={{
                              fontSize: "0.75rem",
                              borderColor: "var(--av-border)",
                            }}
                          >
                            <span className="fw-semibold text-truncate">
                              {hit.provider?.name}
                            </span>
                            <span className="text-muted flex-shrink-0">
                              {hit.distanceKm?.toFixed(1)} km ·{" "}
                              {hit.quotedPrice
                                ? formatPkr(hit.quotedPrice)
                                : "Quote"}
                            </span>
                          </button>
                        ))}
                      </div>
                    )}

                    {m.suggestedActions && m.suggestedActions.length > 0 && (
                      <div className="d-flex flex-wrap gap-1 mt-2">
                        {m.suggestedActions.map((act) => (
                          <button
                            key={act.route + act.label}
                            type="button"
                            onClick={() => navigate(act.route)}
                            className="av-tag av-tag-aubergine border-0"
                            style={{ cursor: "pointer", fontSize: "0.72rem" }}
                          >
                            {act.label} &rarr;
                          </button>
                        ))}
                      </div>
                    )}
                  </div>
                  <div
                    className="text-muted mt-1 px-1"
                    style={{ fontSize: "0.66rem" }}
                  >
                    {formatTime(m.timestamp)}
                    {m.fallbackUsed ? " · Local fallback" : ""}
                  </div>
                </div>
              ))
            )}

            {sending && (
              <div
                className="av-ai-msg-bot d-inline-flex align-items-center gap-2"
                aria-label="Assistant is typing"
              >
                <span
                  className="spinner-border spinner-border-sm"
                  style={{ color: "var(--av-aubergine)" }}
                  role="status"
                />
                <span className="small text-muted">Thinking...</span>
              </div>
            )}

            {errorMsg && (
              <div className="alert alert-danger py-2 px-3 small mb-0 d-flex align-items-center justify-content-between gap-2">
                <span>{errorMsg}</span>
                {lastFailedText && (
                  <button
                    type="button"
                    onClick={() => sendMessage(lastFailedText)}
                    className="btn btn-sm btn-outline-danger py-0 px-2"
                  >
                    Retry
                  </button>
                )}
              </div>
            )}
            <div ref={endRef} />
          </div>

          <form onSubmit={handleSubmit} className="av-ai-input-bar">
            <label htmlFor="av-ai-input" className="visually-hidden">
              Ask Availync AI Assistant
            </label>
            <textarea
              ref={inputRef}
              id="av-ai-input"
              rows={1}
              maxLength={1500}
              className="av-ai-textarea"
              placeholder="Ask anything or describe your service need..."
              value={input}
              onChange={(e) => setInput(e.target.value)}
              onKeyDown={handleKeyDown}
              disabled={sending}
            />
            <button
              type="submit"
              disabled={sending || !input.trim()}
              className="av-ai-send-btn"
              aria-label="Send message"
            >
              <svg
                width="17"
                height="17"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="2.2"
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                <line x1="22" y1="2" x2="11" y2="13" />
                <polygon points="22 2 15 22 11 13 2 9 22 2" />
              </svg>
            </button>
          </form>
        </section>
      )}

      <button
        ref={fabRef}
        type="button"
        className={`av-ai-fab av-btn-press${dragging ? " is-dragging" : ""}`}
        style={fabStyle}
        onPointerDown={handleFabPointerDown}
        onClick={handleFabClick}
        onKeyDown={handleFabKeyDown}
        aria-label={
          open ? "Close Availync AI Assistant" : "Open Availync AI Assistant"
        }
        aria-expanded={open}
        title="Availync AI Assistant (drag to move, Alt+Home to reset)"
      >
        {open ? (
          <svg
            width="22"
            height="22"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.2"
            strokeLinecap="round"
            aria-hidden="true"
          >
            <line x1="6" y1="6" x2="18" y2="18" />
            <line x1="18" y1="6" x2="6" y2="18" />
          </svg>
        ) : (
          <svg
            width="23"
            height="23"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
          >
            <path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z" />
            <circle cx="9" cy="10" r="1" fill="currentColor" />
            <circle cx="12" cy="10" r="1" fill="currentColor" />
            <circle cx="15" cy="10" r="1" fill="currentColor" />
          </svg>
        )}
      </button>
    </>
  );
}
