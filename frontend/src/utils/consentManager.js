export const CONSENT_VERSION = '2026-12';
export const CONSENT_STORAGE_KEY = 'availync_cookie_consent_v1';

// Honest capability flags: Availync does not currently embed third-party analytics
// or ad-tracking scripts in this release. Consent preferences are stored and enforced
// proactively so no optional script can execute unless both configured and consented.
export const ANALYTICS_INTEGRATION_ACTIVE = false;
export const MARKETING_INTEGRATION_ACTIVE = false;

export const DEFAULT_CONSENT = {
  version: CONSENT_VERSION,
  decided: false,
  essential: true,
  analytics: false,
  marketing: false,
  updatedAt: null,
};

export function readConsentPreference() {
  try {
    const raw = window.localStorage.getItem(CONSENT_STORAGE_KEY);
    if (!raw) return { ...DEFAULT_CONSENT };
    const parsed = JSON.parse(raw);
    if (parsed.version !== CONSENT_VERSION) {
      return { ...DEFAULT_CONSENT };
    }
    return {
      version: CONSENT_VERSION,
      decided: Boolean(parsed.decided),
      essential: true,
      analytics: Boolean(parsed.analytics),
      marketing: Boolean(parsed.marketing),
      updatedAt: parsed.updatedAt || null,
    };
  } catch {
    return { ...DEFAULT_CONSENT };
  }
}

export function writeConsentPreference(next) {
  const record = {
    version: CONSENT_VERSION,
    decided: true,
    essential: true,
    analytics: Boolean(next.analytics),
    marketing: Boolean(next.marketing),
    updatedAt: new Date().toISOString(),
  };

  try {
    window.localStorage.setItem(CONSENT_STORAGE_KEY, JSON.stringify(record));
  } catch {
    // ignore storage quota errors
  }

  if (!record.analytics || !record.marketing) {
    purgeOptionalClientStorage(record);
  }
  return record;
}

export function canRunAnalytics(consent) {
  return Boolean(ANALYTICS_INTEGRATION_ACTIVE && consent?.decided && consent?.analytics);
}

export function canRunMarketing(consent) {
  return Boolean(MARKETING_INTEGRATION_ACTIVE && consent?.decided && consent?.marketing);
}

export function purgeOptionalClientStorage(consent) {
  try {
    if (!consent?.analytics) {
      Object.keys(window.localStorage)
        .filter((k) => k.startsWith('availync_analytics_'))
        .forEach((k) => window.localStorage.removeItem(k));
    }
    if (!consent?.marketing) {
      Object.keys(window.localStorage)
        .filter((k) => k.startsWith('availync_marketing_'))
        .forEach((k) => window.localStorage.removeItem(k));
    }
  } catch {
    // ignore storage access issues
  }
}
