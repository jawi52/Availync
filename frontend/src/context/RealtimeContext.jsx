import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import { useAuth } from './AuthContext.jsx';
import { notificationsApi } from '../services/notificationsApi.js';
import { messagingApi } from '../services/messagingApi.js';

const RealtimeContext = createContext(null);

const BASE_URL = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/$/, '');

function createHubConnection(path) {
  return new signalR.HubConnectionBuilder()
    .withUrl(`${BASE_URL}${path}`, {
      withCredentials: true,
    })
    .withAutomaticReconnect([0, 2000, 5000, 10000, 20000])
    .configureLogging(signalR.LogLevel.Warning)
    .build();
}

export function RealtimeProvider({ children }) {
  const { isAuthenticated, user, isAdmin, hasProviderProfile, activeMode } = useAuth();
  const effectiveRole = isAdmin
    ? ''
    : hasProviderProfile && activeMode === 'provider'
      ? 'provider'
      : 'customer';
  const [unreadNotifications, setUnreadNotifications] = useState(0);
  const [unreadMessages, setUnreadMessages] = useState(0);
  const [connectionState, setConnectionState] = useState('disconnected');

  const notifListenersRef = useRef(new Set());
  const msgListenersRef = useRef(new Set());
  const readListenersRef = useRef(new Set());
  const clearedListenersRef = useRef(new Set());
  const chatConnRef = useRef(null);
  const userIdRef = useRef(null);
  const roleRef = useRef(effectiveRole);

  useEffect(() => {
    userIdRef.current = user?.id ?? null;
  }, [user]);

  useEffect(() => {
    roleRef.current = effectiveRole;
  }, [effectiveRole]);

  const refreshUnreadCounts = useCallback(async () => {
    if (!isAuthenticated) {
      setUnreadNotifications(0);
      setUnreadMessages(0);
      return;
    }

    const role = roleRef.current;
    try {
      const [notifRes, msgRes] = await Promise.all([
        notificationsApi.getUnreadCount(role).catch(() => ({ unreadCount: 0 })),
        messagingApi.getUnreadCount(role).catch(() => ({ unreadCount: 0 })),
      ]);
      if (roleRef.current !== role) return;
      setUnreadNotifications(Number(notifRes?.unreadCount || 0));
      setUnreadMessages(Number(msgRes?.unreadCount || 0));
    } catch {
      // Keep previous counts on transient network error
    }
  }, [isAuthenticated]);

  useEffect(() => {
    if (!isAuthenticated) return undefined;
    const id = setTimeout(() => {
      refreshUnreadCounts();
    }, 0);
    return () => clearTimeout(id);
  }, [isAuthenticated, effectiveRole, refreshUnreadCounts]);

  useEffect(() => {
    if (!isAuthenticated || !user?.id) {
      return;
    }

    let active = true;
    const notifConn = createHubConnection('/hubs/notifications');
    const chatConn = createHubConnection('/hubs/chat');
    chatConnRef.current = chatConn;

    notifConn.on('NotificationReceived', (payload) => {
      if (!active) return;
      // Re-fetch mode-scoped unread count instead of blindly incrementing across roles.
      refreshUnreadCounts();
      notifListenersRef.current.forEach((fn) => {
        try {
          fn(payload);
        } catch {
          // ignore subscriber errors
        }
      });
    });

    chatConn.on('MessageReceived', (message) => {
      if (!active) return;
      if (message?.senderUserId !== userIdRef.current) {
        refreshUnreadCounts();
      }
      msgListenersRef.current.forEach((fn) => {
        try {
          fn(message);
        } catch {
          // ignore subscriber errors
        }
      });
    });

    chatConn.on('MessagesRead', (payload) => {
      if (!active) return;
      if (payload?.readByUserId === userIdRef.current) {
        refreshUnreadCounts();
      }
      readListenersRef.current.forEach((fn) => {
        try {
          fn(payload);
        } catch {
          // ignore subscriber errors
        }
      });
    });

    chatConn.on('ConversationCleared', (payload) => {
      if (!active) return;
      refreshUnreadCounts();
      clearedListenersRef.current.forEach((fn) => {
        try {
          fn(payload);
        } catch {
          // ignore subscriber errors
        }
      });
    });

    const handleReconnected = () => {
      if (!active) return;
      setConnectionState('connected');
      refreshUnreadCounts();
    };

    const handleReconnecting = () => {
      if (active) setConnectionState('reconnecting');
    };

    const handleClose = () => {
      if (active) setConnectionState('disconnected');
    };

    notifConn.onreconnected(handleReconnected);
    notifConn.onreconnecting(handleReconnecting);
    notifConn.onclose(handleClose);
    chatConn.onreconnected(handleReconnected);
    chatConn.onreconnecting(handleReconnecting);
    chatConn.onclose(handleClose);

    async function startConnections() {
      await refreshUnreadCounts();
      try {
        await Promise.all([notifConn.start(), chatConn.start()]);
        if (active) setConnectionState('connected');
      } catch {
        if (active) setConnectionState('disconnected');
      }
    }

    startConnections();

    return () => {
      active = false;
      chatConnRef.current = null;
      notifConn.off('NotificationReceived');
      chatConn.off('MessageReceived');
      chatConn.off('MessagesRead');
      chatConn.off('ConversationCleared');
      notifConn.stop().catch(() => {});
      chatConn.stop().catch(() => {});
    };
  }, [isAuthenticated, user?.id, refreshUnreadCounts]);

  const subscribeNotifications = useCallback((fn) => {
    notifListenersRef.current.add(fn);
    return () => notifListenersRef.current.delete(fn);
  }, []);

  const subscribeMessages = useCallback((fn) => {
    msgListenersRef.current.add(fn);
    return () => msgListenersRef.current.delete(fn);
  }, []);

  const subscribeReadReceipts = useCallback((fn) => {
    readListenersRef.current.add(fn);
    return () => readListenersRef.current.delete(fn);
  }, []);

  const subscribeConversationCleared = useCallback((fn) => {
    clearedListenersRef.current.add(fn);
    return () => clearedListenersRef.current.delete(fn);
  }, []);

  return (
    <RealtimeContext.Provider
      value={{
        unreadNotifications: isAuthenticated ? unreadNotifications : 0,
        unreadMessages: isAuthenticated ? unreadMessages : 0,
        setUnreadNotifications,
        setUnreadMessages,
        refreshUnreadCounts,
        connectionState: isAuthenticated ? connectionState : 'disconnected',
        subscribeNotifications,
        subscribeMessages,
        subscribeReadReceipts,
        subscribeConversationCleared,
      }}
    >
      {children}
    </RealtimeContext.Provider>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useRealtime() {
  const ctx = useContext(RealtimeContext);
  if (!ctx) throw new Error('useRealtime must be used inside RealtimeProvider');
  return ctx;
}
