import { createContext, useCallback, useContext, useState } from 'react';
import {
  ANALYTICS_INTEGRATION_ACTIVE,
  CONSENT_VERSION,
  MARKETING_INTEGRATION_ACTIVE,
  canRunAnalytics,
  canRunMarketing,
  readConsentPreference,
  writeConsentPreference,
} from '../utils/consentManager.js';

const CookieConsentContext = createContext(null);

export function CookieConsentProvider({ children }) {
  const [consent, setConsent] = useState(() => readConsentPreference());
  const [modalOpen, setModalOpen] = useState(false);

  const saveConsent = useCallback((next) => {
    const record = writeConsentPreference(next);
    setConsent(record);
    setModalOpen(false);
  }, []);

  const acceptAll = useCallback(() => saveConsent({ analytics: true, marketing: true }), [saveConsent]);
  const rejectOptional = useCallback(() => saveConsent({ analytics: false, marketing: false }), [saveConsent]);
  const openPreferences = useCallback(() => setModalOpen(true), []);
  const closePreferences = useCallback(() => setModalOpen(false), []);

  return (
    <CookieConsentContext.Provider
      value={{
        consent,
        consentVersion: CONSENT_VERSION,
        analyticsActive: ANALYTICS_INTEGRATION_ACTIVE,
        marketingActive: MARKETING_INTEGRATION_ACTIVE,
        canRunAnalytics: canRunAnalytics(consent),
        canRunMarketing: canRunMarketing(consent),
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
