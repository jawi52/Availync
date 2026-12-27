import { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { authApi } from '../services/authApi.js';

const AuthContext = createContext(null);
const ACTIVE_MODE_KEY_PREFIX = 'availync_active_mode:';

function readStoredMode(userId) {
  if (!userId) return 'customer';
  try {
    const raw = localStorage.getItem(`${ACTIVE_MODE_KEY_PREFIX}${userId}`);
    return raw === 'provider' ? 'provider' : 'customer';
  } catch {
    return 'customer';
  }
}

function writeStoredMode(userId, mode) {
  if (!userId) return;
  try {
    localStorage.setItem(`${ACTIVE_MODE_KEY_PREFIX}${userId}`, mode);
  } catch {
    // ignore storage errors
  }
}

function resolveValidatedMode(me, requestedMode) {
  if (!me) return 'customer';
  const canUseProvider = Boolean(me.hasProviderProfile);
  if (!canUseProvider) return 'customer';
  if (requestedMode === 'provider' || requestedMode === 'customer') {
    return requestedMode;
  }
  return readStoredMode(me.id);
}

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null);
  const [loading, setLoading] = useState(true);
  const [activeMode, setActiveModeState] = useState('customer');

  const applyAuthenticatedUser = useCallback((me) => {
    setUser(me);
    if (!me) {
      setActiveModeState('customer');
      return;
    }
    setActiveModeState((prev) => {
      const stored = readStoredMode(me.id);
      const next = resolveValidatedMode(me, stored || prev);
      if (me.hasProviderProfile) {
        writeStoredMode(me.id, next);
      } else {
        writeStoredMode(me.id, 'customer');
      }
      return next;
    });
  }, []);

  const refreshUser = useCallback(async () => {
    try {
      const session = await authApi.getSession();
      const me = session?.authenticated ? session.user : null;
      applyAuthenticatedUser(me);
      return me;
    } catch {
      applyAuthenticatedUser(null);
      return null;
    } finally {
      setLoading(false);
    }
  }, [applyAuthenticatedUser]);

  useEffect(() => {
    let active = true;
    authApi
      .getSession()
      .then((session) => {
        if (active) applyAuthenticatedUser(session?.authenticated ? session.user : null);
      })
      .catch(() => {
        if (active) applyAuthenticatedUser(null);
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [applyAuthenticatedUser]);

  // Synchronize validated activeMode across browser tabs for the same user
  useEffect(() => {
    if (!user?.id) return undefined;
    const key = `${ACTIVE_MODE_KEY_PREFIX}${user.id}`;
    const onStorage = (e) => {
      if (e.key !== key) return;
      const next = resolveValidatedMode(user, e.newValue);
      setActiveModeState(next);
    };
    window.addEventListener('storage', onStorage);
    return () => window.removeEventListener('storage', onStorage);
  }, [user]);

  const setActiveMode = useCallback(
    (nextMode) => {
      const validated = resolveValidatedMode(user, nextMode);
      setActiveModeState(validated);
      if (user?.id) {
        writeStoredMode(user.id, validated);
      }
    },
    [user]
  );

  const login = useCallback(
    async (credentials) => {
      await authApi.login(credentials);
      return refreshUser();
    },
    [refreshUser]
  );

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      setUser(null);
      setActiveModeState('customer');
    }
  }, []);

  const roles = user?.roles || [];
  const isAdmin = roles.some((r) => r.toLowerCase() === 'admin');
  const hasProviderProfile = Boolean(user?.hasProviderProfile);
  const effectiveActiveMode = hasProviderProfile ? activeMode : 'customer';

  return (
    <AuthContext.Provider
      value={{
        user,
        loading,
        isAuthenticated: Boolean(user),
        isAdmin,
        hasProviderProfile,
        activeMode: effectiveActiveMode,
        setActiveMode,
        refreshUser,
        login,
        logout,
      }}
    >
      {children}
    </AuthContext.Provider>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider');
  return ctx;
}

// Manages authenticated user state from the session endpoint and persists validated workspace mode.
