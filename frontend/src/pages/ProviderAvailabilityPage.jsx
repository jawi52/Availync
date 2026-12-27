import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { EmptyState, ErrorBanner, LoadingState } from '../components/StateBanner.jsx';
import { availabilityApi } from '../services/availabilityApi.js';
import { providersApi } from '../services/providersApi.js';
import {
  DAYS_OF_WEEK,
  formatDateTimePkt,
  minutesToTimeInput,
  timeStringToMinutes,
  toUtcIsoWholeSeconds,
} from '../utils/formatters.js';

export default function ProviderAvailabilityPage() {
  const [daySchedule, setDaySchedule] = useState(() =>
    DAYS_OF_WEEK.map((d) => ({
      dayOfWeek: d.value,
      label: d.label,
      short: d.short,
      enabled: d.value >= 1 && d.value <= 5,
      startTime: '09:00',
      endTime: '18:00',
    }))
  );

  const [exceptions, setExceptions] = useState([]);
  const [previewIntervals, setPreviewIntervals] = useState([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [submittingException, setSubmittingException] = useState(false);
  const [error, setError] = useState(null);
  const [onboardingRequired, setOnboardingRequired] = useState(false);
  const [suspended, setSuspended] = useState(false);
  const [saveMessage, setSaveMessage] = useState(null);

  const [showExForm, setShowExForm] = useState(false);
  const [exDate, setExDate] = useState('');
  const [exStart, setExStart] = useState('09:00');
  const [exEnd, setExEnd] = useState('18:00');
  const [exAvailable, setExAvailable] = useState(false);
  const [exReason, setExReason] = useState('');

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError(null);
    setOnboardingRequired(false);
    setSuspended(false);
    try {
      const prof = await providersApi.getMyProfile().catch((err) => {
        if (err?.status === 404) return null;
        throw err;
      });
      if (!prof) {
        setOnboardingRequired(true);
        return;
      }
      if (prof.profileStatus === 'Suspended') {
        setSuspended(true);
        return;
      }

      const now = new Date();
      const fromUtc = now.toISOString().replace(/\.\d{3}Z$/, 'Z');
      const toUtc = new Date(now.getTime() + 7 * 86400000).toISOString().replace(/\.\d{3}Z$/, 'Z');

      const [rules, exList, prev] = await Promise.all([
        availabilityApi.getRules(),
        availabilityApi.getExceptions(fromUtc, toUtc),
        availabilityApi.getPreview(fromUtc, toUtc),
      ]);

      const ruleArr = Array.isArray(rules) ? rules : [];
      setDaySchedule((prevSched) =>
        prevSched.map((item) => {
          const match = ruleArr.find((r) => r.dayOfWeek === item.dayOfWeek);
          if (!match) return { ...item, enabled: false };
          return {
            ...item,
            enabled: true,
            startTime: minutesToTimeInput(match.startMinute),
            endTime: minutesToTimeInput(match.endMinute),
          };
        })
      );
      setExceptions(Array.isArray(exList) ? exList : []);
      setPreviewIntervals(Array.isArray(prev) ? prev : []);
    } catch (err) {
      setError(err);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const id = setTimeout(() => {
      loadAll();
    }, 0);
    return () => clearTimeout(id);
  }, [loadAll]);

  const handleSaveRules = async () => {
    setError(null);
    setSaveMessage(null);
    const payloadRules = [];
    for (const d of daySchedule) {
      if (!d.enabled) continue;
      const startMinute = timeStringToMinutes(d.startTime);
      const endMinute = timeStringToMinutes(d.endTime);
      if (endMinute <= startMinute) {
        setError(`${d.label}: End time must be after start time.`);
        return;
      }
      payloadRules.push({ dayOfWeek: d.dayOfWeek, startMinute, endMinute });
    }

    setSaving(true);
    try {
      await availabilityApi.saveRules(payloadRules);
      setSaveMessage('Weekly availability saved.');
      await loadAll();
    } catch (err) {
      setError(err);
    } finally {
      setSaving(false);
    }
  };

  const handleAddException = async (e) => {
    e.preventDefault();
    setError(null);
    setSaveMessage(null);
    const startsAtUtc = toUtcIsoWholeSeconds(exDate, exStart);
    const endsAtUtc = toUtcIsoWholeSeconds(exDate, exEnd);
    if (!startsAtUtc || !endsAtUtc) {
      setError('Please enter a valid date and time range.');
      return;
    }
    setSubmittingException(true);
    try {
      await availabilityApi.createException({
        startsAtUtc,
        endsAtUtc,
        isAvailable: exAvailable,
        reason: exReason.trim() || null,
      });
      setShowExForm(false);
      setExReason('');
      setSaveMessage('Availability exception saved.');
      await loadAll();
    } catch (err) {
      setError(err);
    } finally {
      setSubmittingException(false);
    }
  };

  const handleDeleteException = async (id) => {
    setError(null);
    setSaveMessage(null);
    try {
      await availabilityApi.deleteException(id);
      setSaveMessage('Availability exception removed.');
      await loadAll();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="av-page-enter">
      <div className="d-flex flex-wrap align-items-center justify-content-between gap-3 mb-4">
        <div>
          <h1 className="av-serif-heading h2 mb-1" style={{ color: 'var(--av-dark)' }}>Availability</h1>
          <p className="text-muted small mb-0">Set your weekly hours in Pakistan time.</p>
        </div>
        <button
          type="button"
          onClick={handleSaveRules}
          disabled={saving || loading || onboardingRequired || suspended}
          className="av-btn av-btn-aubergine av-btn-press px-4"
        >
          {saving ? 'Saving...' : 'Save changes'}
        </button>
      </div>

      {loading && <LoadingState message="Loading availability schedule..." />}
      <ErrorBanner error={error} onRetry={loadAll} />
      {saveMessage && (
        <div className="alert alert-success py-2 small">{saveMessage}</div>
      )}

      {!loading && onboardingRequired && (
        <EmptyState
          title="Complete your provider profile first"
          description="Set up your base location and service details before configuring weekly availability."
          action={<Link to="/become-a-pro" className="av-btn av-btn-aubergine av-btn-press btn-sm px-4">Start provider setup</Link>}
        />
      )}
      {!loading && suspended && (
        <div className="alert alert-warning small" role="alert">
          Your provider profile is currently suspended and availability cannot be modified.
        </div>
      )}

      {!loading && !onboardingRequired && !suspended && (
        <div className="row g-4">

          <div className="col-lg-7">
            <div className="av-card p-4">
              <h2 className="h6 fw-bold mb-3">Weekly hours</h2>
              <div className="d-flex flex-column gap-3">
                {daySchedule.map((day, idx) => (
                  <div
                    key={day.dayOfWeek}
                    className="d-flex flex-wrap align-items-center justify-content-between gap-2"
                  >
                    <div className="d-flex align-items-center gap-3" style={{ minWidth: 150 }}>
                      <span className="fw-medium small" style={{ width: 90 }}>
                        {day.label}
                      </span>
                      <div className="form-check form-switch m-0">
                        <input
                          type="checkbox"
                          className="form-check-input"
                          role="switch"
                          checked={day.enabled}
                          aria-label={`Enable ${day.label}`}
                          onChange={(e) => {
                            const checked = e.target.checked;
                            setDaySchedule((prev) =>
                              prev.map((d, i) => (i === idx ? { ...d, enabled: checked } : d))
                            );
                          }}
                        />
                      </div>
                    </div>

                    <div className="d-flex align-items-center gap-2">
                      <input
                        type="time"
                        disabled={!day.enabled}
                        className="av-input av-input-pill py-1 px-3"
                        style={{ width: 130 }}
                        value={day.enabled ? day.startTime : ''}
                        onChange={(e) => {
                          const val = e.target.value;
                          setDaySchedule((prev) =>
                            prev.map((d, i) => (i === idx ? { ...d, startTime: val } : d))
                          );
                        }}
                      />
                      <span className="small text-muted">to</span>
                      <input
                        type="time"
                        disabled={!day.enabled}
                        className="av-input av-input-pill py-1 px-3"
                        style={{ width: 130 }}
                        value={day.enabled ? day.endTime : ''}
                        onChange={(e) => {
                          const val = e.target.value;
                          setDaySchedule((prev) =>
                            prev.map((d, i) => (i === idx ? { ...d, endTime: val } : d))
                          );
                        }}
                      />
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>

          <div className="col-lg-5 d-flex flex-column gap-4">
            <div className="av-card p-4">
              <h2 className="h6 fw-bold mb-3">Exceptions</h2>
              {exceptions.length === 0 ? (
                <p className="small text-muted mb-3">No upcoming exceptions in the next 7 days.</p>
              ) : (
                <div className="d-flex flex-column gap-2 mb-3">
                  {exceptions.map((ex) => (
                    <div
                      key={ex.exceptionId}
                      className="d-flex align-items-center justify-content-between gap-2 pb-2 border-bottom"
                      style={{ borderColor: 'var(--av-border)' }}
                    >
                      <div>
                        <div className="fw-bold small">{formatDateTimePkt(ex.startsAtUtc)}</div>
                        <div className="small text-muted">{ex.reason || 'Schedule override'}</div>
                      </div>
                      <div className="d-flex align-items-center gap-2">
                        <span className={`av-tag ${ex.isAvailable ? 'av-tag-cream' : 'av-tag-danger'}`}>
                          {ex.isAvailable ? 'Added' : 'Off'}
                        </span>
                        <button
                          type="button"
                          onClick={() => handleDeleteException(ex.exceptionId)}
                          className="btn btn-link btn-sm text-danger p-0 text-decoration-none"
                          aria-label="Delete exception"
                        >
                          &#10005;
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}

              {showExForm ? (
                <form onSubmit={handleAddException} className="d-flex flex-column gap-2 mt-2">
                  <input
                    type="date"
                    required
                    className="av-input av-input-rounded py-1"
                    value={exDate}
                    onChange={(e) => setExDate(e.target.value)}
                  />
                  <div className="row g-2">
                    <div className="col-6">
                      <input
                        type="time"
                        required
                        className="av-input av-input-rounded py-1"
                        value={exStart}
                        onChange={(e) => setExStart(e.target.value)}
                      />
                    </div>
                    <div className="col-6">
                      <input
                        type="time"
                        required
                        className="av-input av-input-rounded py-1"
                        value={exEnd}
                        onChange={(e) => setExEnd(e.target.value)}
                      />
                    </div>
                  </div>
                  <select
                    className="av-select av-input-rounded py-1"
                    value={exAvailable ? 'true' : 'false'}
                    onChange={(e) => setExAvailable(e.target.value === 'true')}
                  >
                    <option value="false">Day / hours off</option>
                    <option value="true">Extra available hours</option>
                  </select>
                  <input
                    type="text"
                    className="av-input av-input-rounded py-1"
                    placeholder="Reason (optional)"
                    value={exReason}
                    onChange={(e) => setExReason(e.target.value)}
                  />
                  <div className="d-flex gap-2">
                    <button type="submit" disabled={submittingException} className="av-btn av-btn-aubergine btn-sm">
                      {submittingException ? 'Saving...' : 'Save exception'}
                    </button>
                    <button
                      type="button"
                      onClick={() => setShowExForm(false)}
                      className="av-btn av-btn-ghost btn-sm"
                    >
                      Cancel
                    </button>
                  </div>
                </form>
              ) : (
                <button
                  type="button"
                  onClick={() => setShowExForm(true)}
                  className="av-btn av-btn-outline av-btn-press btn-sm px-3"
                >
                  Add exception
                </button>
              )}
            </div>

            <div className="av-card p-4">
              <h2 className="h6 fw-bold mb-2">Effective availability preview</h2>
              <p className="small text-muted mb-3">
                {previewIntervals.length} effective interval(s) in the next 7 days.
              </p>
              <div className="av-avail-bars">
                {daySchedule.map((d) => {
                  const mins = d.enabled
                    ? Math.max(0, timeStringToMinutes(d.endTime) - timeStringToMinutes(d.startTime))
                    : 0;
                  const pct = mins > 0 ? Math.min(100, Math.max(30, Math.round((mins / 600) * 100))) : 0;
                  return (
                    <div key={d.dayOfWeek} className="av-avail-bar-col">
                      <div
                        className={`av-avail-bar ${!d.enabled ? 'is-off' : ''}`}
                        style={{ height: `${pct}%` }}
                      />
                      <span className="small text-muted">{d.short}</span>
                    </div>
                  );
                })}
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
