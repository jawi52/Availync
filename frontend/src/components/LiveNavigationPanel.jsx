import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import AvailyncMap from './AvailyncMap.jsx';
import { locationsApi } from '../services/locationsApi.js';

function haversineMeters(lat1, lon1, lat2, lon2) {
  const R = 6371000;
  const toRad = (d) => (d * Math.PI) / 180;
  const dLat = toRad(lat2 - lat1);
  const dLon = toRad(lon2 - lon1);
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(toRad(lat1)) * Math.cos(toRad(lat2)) * Math.sin(dLon / 2) ** 2;
  return R * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
}

function formatStepDist(meters) {
  if (!Number.isFinite(meters) || meters <= 0) return 'Now';
  if (meters < 1000) return `${Math.round(meters)} m`;
  return `${(meters / 1000).toFixed(1)} km`;
}

function ManeuverArrow({ type, modifier }) {
  const mod = (modifier || '').toLowerCase();
  const t = (type || '').toLowerCase();

  if (t === 'arrive') {
    return (
      <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.3" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" />
        <circle cx="12" cy="10" r="3" />
      </svg>
    );
  }
  if (mod.includes('left')) {
    return (
      <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M9 14L4 9l5-5" />
        <path d="M20 20v-7a4 4 0 0 0-4-4H4" />
      </svg>
    );
  }
  if (mod.includes('right')) {
    return (
      <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M15 14l5-5-5-5" />
        <path d="M4 20v-7a4 4 0 0 1 4-4h12" />
      </svg>
    );
  }
  if (mod.includes('uturn')) {
    return (
      <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="M9 14l-4 4-4-4" />
        <path d="M5 18V9a6 6 0 0 1 12 0v11" />
      </svg>
    );
  }
  return (
    <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <line x1="12" y1="19" x2="12" y2="5" />
      <polyline points="5 12 12 5 19 12" />
    </svg>
  );
}

export default function LiveNavigationPanel({
  initialRoute,
  onRouteUpdated,
  onClose,
}) {
  const [route, setRoute] = useState(initialRoute);
  const [navigating, setNavigating] = useState(true);
  const [followUser, setFollowUser] = useState(true);
  const [voiceOn, setVoiceOn] = useState(false);
  const [showAllSteps, setShowAllSteps] = useState(false);
  const [fullscreen, setFullscreen] = useState(false);
  const [stepIdx, setStepIdx] = useState(0);
  const [livePos, setLivePos] = useState(() => ({
    lat: initialRoute.originLatitude,
    lng: initialRoute.originLongitude,
    heading: null,
  }));
  const [gpsStatus, setGpsStatus] = useState(() =>
    typeof navigator !== 'undefined' && navigator.geolocation ? 'connecting' : 'unavailable'
  ); // connecting | active | unavailable
  const [rerouting, setRerouting] = useState(false);
  const [arrived, setArrived] = useState(false);

  const lastRerouteAtRef = useRef(0);
  const lastSpokenIdxRef = useRef(-1);

  useEffect(() => {
    const id = setTimeout(() => {
      setRoute(initialRoute);
      setStepIdx(0);
      setArrived(false);
    }, 0);
    return () => clearTimeout(id);
  }, [initialRoute]);

  const steps = useMemo(() => {
    if (Array.isArray(route?.steps) && route.steps.length > 0) return route.steps;
    return [
      {
        instruction: `Head toward ${route.destinationAddress || route.destinationLabel || 'customer destination'}`,
        maneuverType: 'depart',
        modifier: 'straight',
        distanceMeters: (route.distanceKm || 0) * 1000,
        durationSeconds: (route.durationMinutes || 0) * 60,
        latitude: route.originLatitude,
        longitude: route.originLongitude,
      },
      {
        instruction: `Arrive at ${route.destinationAddress || route.destinationLabel || 'customer destination'}`,
        maneuverType: 'arrive',
        modifier: null,
        distanceMeters: 0,
        durationSeconds: 0,
        latitude: route.destinationLatitude,
        longitude: route.destinationLongitude,
      },
    ];
  }, [route]);

  const currentStep = steps[Math.min(stepIdx, steps.length - 1)];

  const speakInstruction = useCallback(
    (text) => {
      if (!voiceOn || typeof window === 'undefined' || !('speechSynthesis' in window)) return;
      try {
        window.speechSynthesis.cancel();
        const utter = new SpeechSynthesisUtterance(text);
        utter.rate = 1.0;
        window.speechSynthesis.speak(utter);
      } catch {
        // ignore speech errors
      }
    },
    [voiceOn]
  );

  useEffect(() => {
    if (navigating && voiceOn && currentStep && lastSpokenIdxRef.current !== stepIdx) {
      lastSpokenIdxRef.current = stepIdx;
      speakInstruction(currentStep.instruction);
    }
  }, [navigating, voiceOn, stepIdx, currentStep, speakInstruction]);

  const triggerReroute = useCallback(
    async (lat, lng) => {
      if (rerouting || Date.now() - lastRerouteAtRef.current < 15000) return;
      lastRerouteAtRef.current = Date.now();
      setRerouting(true);
      try {
        const updated = await locationsApi.getJobDirections(route.jobId, lat, lng);
        const nextRoute = { jobId: route.jobId, ...updated };
        setRoute(nextRoute);
        setStepIdx(0);
        if (onRouteUpdated) onRouteUpdated(nextRoute);
      } catch {
        // keep current route on transient error
      } finally {
        setRerouting(false);
      }
    },
    [route.jobId, rerouting, onRouteUpdated]
  );

  // Live GPS watcher when navigating
  useEffect(() => {
    if (!navigating || !navigator.geolocation) {
      return undefined;
    }

    const watchId = navigator.geolocation.watchPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lng = pos.coords.longitude;
        const heading = pos.coords.heading;
        setGpsStatus('active');
        setLivePos({ lat, lng, heading });

        const distToDest = haversineMeters(lat, lng, route.destinationLatitude, route.destinationLongitude);
        if (distToDest <= 50) {
          setArrived(true);
          setStepIdx(steps.length - 1);
          return;
        }

        // Advance step if close to next maneuver waypoint
        if (stepIdx + 1 < steps.length) {
          const next = steps[stepIdx + 1];
          const distToNext = haversineMeters(lat, lng, next.latitude, next.longitude);
          if (distToNext <= 45) {
            setStepIdx((i) => Math.min(i + 1, steps.length - 1));
          } else if (distToNext > 2500 && route.routingSource === 'OSRM') {
            triggerReroute(lat, lng);
          }
        }
      },
      () => {
        setGpsStatus('unavailable');
      },
      { enableHighAccuracy: true, maximumAge: 3000, timeout: 10000 }
    );

    return () => {
      navigator.geolocation.clearWatch(watchId);
    };
  }, [navigating, route.destinationLatitude, route.destinationLongitude, route.routingSource, steps, stepIdx, triggerReroute]);

  const remainingMeters = useMemo(() => {
    if (arrived) return 0;
    if (gpsStatus === 'active') {
      return haversineMeters(livePos.lat, livePos.lng, route.destinationLatitude, route.destinationLongitude);
    }
    return steps.slice(stepIdx).reduce((sum, s) => sum + (s.distanceMeters || 0), 0);
  }, [arrived, gpsStatus, livePos, route.destinationLatitude, route.destinationLongitude, steps, stepIdx]);

  const remainingMinutes = useMemo(() => {
    if (arrived) return 0;
    if (gpsStatus === 'active') {
      return Math.max(1, Math.round((remainingMeters / 1000 / 28) * 60));
    }
    const secs = steps.slice(stepIdx).reduce((sum, s) => sum + (s.durationSeconds || 0), 0);
    return Math.max(1, Math.round(secs / 60));
  }, [arrived, gpsStatus, remainingMeters, steps, stepIdx]);

  const containerStyle = fullscreen
    ? {
        position: 'fixed',
        inset: 0,
        zIndex: 1055,
        backgroundColor: '#ffffff',
        display: 'flex',
        flexDirection: 'column',
        padding: '0.75rem',
        overflowY: 'auto',
      }
    : undefined;

  return (
    <div className={fullscreen ? '' : 'av-card p-3 p-md-4 mt-4'} style={containerStyle}>
      {/* Top Google-Maps-style Maneuver Banner */}
      <div
        className="rounded-4 p-3 text-white mb-3 d-flex align-items-center justify-content-between gap-3 flex-wrap"
        style={{ background: 'linear-gradient(135deg, #132E26 0%, #1F4B3F 100%)' }}
      >
        <div className="d-flex align-items-center gap-3 min-w-0">
          <div
            className="rounded-3 d-inline-flex align-items-center justify-content-center flex-shrink-0"
            style={{ width: 48, height: 48, backgroundColor: 'rgba(91, 187, 123, 0.22)', color: '#9FDCC0' }}
          >
            <ManeuverArrow type={currentStep?.maneuverType} modifier={currentStep?.modifier} />
          </div>
          <div className="min-w-0">
            <div className="fw-bold" style={{ fontSize: '1.15rem', lineHeight: 1.2 }}>
              {arrived ? 'You have arrived!' : currentStep?.instruction}
            </div>
            <div className="small" style={{ color: 'rgba(255,255,255,0.78)' }}>
              {formatStepDist(currentStep?.distanceMeters)} &middot; Job #{route.jobId} &middot;{' '}
              {gpsStatus === 'active'
                ? 'Live GPS active'
                : gpsStatus === 'connecting'
                  ? 'Acquiring GPS...'
                  : 'Route preview (GPS unavailable)'}
            </div>
          </div>
        </div>

        <div className="d-flex align-items-center gap-2 flex-wrap">
          <button
            type="button"
            className="btn btn-sm btn-outline-light rounded-pill px-3"
            onClick={() => setVoiceOn((v) => !v)}
            title={voiceOn ? 'Mute voice guidance' : 'Enable voice guidance'}
          >
            {voiceOn ? 'Voice: On' : 'Voice: Off'}
          </button>
          <button
            type="button"
            className="btn btn-sm btn-outline-light rounded-pill px-3"
            onClick={() => setFollowUser((f) => !f)}
          >
            {followUser ? 'Following' : 'Re-center'}
          </button>
          <button
            type="button"
            className="btn btn-sm btn-outline-light rounded-pill px-3"
            onClick={() => triggerReroute(livePos.lat, livePos.lng)}
            disabled={rerouting}
          >
            {rerouting ? 'Rerouting...' : 'Reroute'}
          </button>
          <button
            type="button"
            className="btn btn-sm btn-light rounded-pill px-3 fw-semibold"
            onClick={() => setFullscreen((fs) => !fs)}
          >
            {fullscreen ? 'Exit Fullscreen' : 'Fullscreen'}
          </button>
        </div>
      </div>

      {/* Interactive MapLibre Canvas with Live Moving GPS Dot */}
      <AvailyncMap
        center={{ lat: livePos.lat, lng: livePos.lng }}
        zoom={followUser ? 15 : 12}
        destinationPin={{
          lat: route.destinationLatitude,
          lng: route.destinationLongitude,
          label: route.destinationAddress || route.destinationLabel || 'Customer destination',
        }}
        markers={[
          {
            id: 'origin',
            lat: route.originLatitude,
            lng: route.originLongitude,
            title: route.originSource === 'BrowserGPS' ? 'Start GPS' : 'Provider base',
          },
        ]}
        routeGeometry={route.routeGeometry}
        livePosition={navigating ? livePos : null}
        followUser={navigating && followUser}
        height={fullscreen ? 460 : 340}
      />

      {/* Bottom Trip Summary & Step Controls */}
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mt-3 pt-2 border-top">
        <div>
          <div className="fw-bold" style={{ color: 'var(--av-aubergine)', fontSize: '1.05rem' }}>
            {arrived
              ? 'Arrived at customer location'
              : `${remainingMinutes} min (${(remainingMeters / 1000).toFixed(1)} km remaining)`}
          </div>
          <div className="small text-muted">
            To: {route.destinationAddress || route.destinationLabel || 'Confirmed location'} &middot;{' '}
            <span>{route.routingSource}</span>
          </div>
        </div>

        <div className="d-flex flex-wrap align-items-center gap-2">
          <button
            type="button"
            className="av-btn av-btn-outline btn-sm"
            onClick={() => setStepIdx((i) => Math.max(0, i - 1))}
            disabled={stepIdx === 0}
          >
            &larr; Prev turn
          </button>
          <button
            type="button"
            className="av-btn av-btn-outline btn-sm"
            onClick={() => setStepIdx((i) => Math.min(steps.length - 1, i + 1))}
            disabled={stepIdx >= steps.length - 1}
          >
            Next turn &rarr;
          </button>
          <button
            type="button"
            className="av-btn av-btn-outline btn-sm"
            onClick={() => setShowAllSteps((s) => !s)}
          >
            {showAllSteps ? 'Hide steps' : `All steps (${steps.length})`}
          </button>
          <button
            type="button"
            className="av-btn av-btn-ghost btn-sm"
            onClick={() => {
              setNavigating(false);
              if (typeof window !== 'undefined' && 'speechSynthesis' in window) {
                window.speechSynthesis.cancel();
              }
              onClose();
            }}
          >
            Exit navigation
          </button>
        </div>
      </div>

      {showAllSteps && (
        <ol className="list-group list-group-numbered mt-3 small">
          {steps.map((s, idx) => (
            <li
              key={`${idx}-${s.instruction}`}
              className={`list-group-item d-flex justify-content-between align-items-center ${
                idx === stepIdx ? 'active' : ''
              }`}
              style={
                idx === stepIdx
                  ? { backgroundColor: 'var(--av-aubergine)', borderColor: 'var(--av-aubergine)' }
                  : undefined
              }
            >
              <span className="ms-2">{s.instruction}</span>
              <span className="badge rounded-pill bg-light text-dark ms-2">
                {formatStepDist(s.distanceMeters)}
              </span>
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}
