import { createContext, useCallback, useContext, useState } from 'react';

const STORAGE_KEY = 'availync_cookie_consent_v1';

const DEFAULT_CONSENT = {
  decided: false,
  essential: true,
  analytics: false,
  marketing: false,
  updatedAt: null,
};

function readStoredConsent() {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (!raw) return DEFAULT_CONSENT;
    const parsed = JSON.parse(raw);
    return {
      decided: Boolean(parsed.decided),
      essential: true,
      analytics: Boolean(parsed.analytics),
      marketing: Boolean(parsed.marketing),
      updatedAt: parsed.updatedAt || null,
    };
  } catch {
    return DEFAULT_CONSENT;
  }
}

const CookieConsentContext = createContext(null);

export function CookieConsentProvider({ children }) {
  const [consent, setConsent] = useState(() => readStoredConsent());
  const [modalOpen, setModalOpen] = useState(false);

  const saveConsent = useCallback((next) => {
    const record = {
      decided: true,
      essential: true,
      analytics: Boolean(next.analytics),
      marketing: Boolean(next.marketing),
      updatedAt: new Date().toISOString(),
    };
    setConsent(record);
    setModalOpen(false);
    try {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(record));
    } catch {
      // ignore storage quota errors
    }
  }, []);

  const acceptAll = useCallback(() => saveConsent({ analytics: true, marketing: true }), [saveConsent]);
  const rejectOptional = useCallback(() => saveConsent({ analytics: false, marketing: false }), [saveConsent]);
  const openPreferences = useCallback(() => setModalOpen(true), []);
  const closePreferences = useCallback(() => setModalOpen(false), []);

  return (
    <CookieConsentContext.Provider
      value={{
        consent,
        modalOpen,
        saveConsent,
        acceptAll,
        rejectOptional,
        openPreferences,
        closePreferences,
      }}
    >
      {children}
    </CookieConsentContext.Provider>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useCookieConsent() {
  const ctx = useContext(CookieConsentContext);
  if (!ctx) throw new Error('useCookieConsent must be used inside CookieConsentProvider');
  return ctx;
}
