import { useEffect, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import BrandLogo from '../components/BrandLogo.jsx';
import LocationSelector from '../components/LocationSelector.jsx';
import { ErrorBanner } from '../components/StateBanner.jsx';
import { findAreaCoordinates, findNearestCityArea } from '../data/pakistanLocations.js';
import { catalogueApi } from '../services/catalogueApi.js';
import { formatPkr } from '../utils/formatters.js';

const STEPS = [
  { num: 1, label: 'Location' },
  { num: 2, label: 'Skills' },
  { num: 3, label: 'Time & budget' },
];

const BUDGET_PRESETS = [2000, 5000, 10000];

export default function CustomerOnboardingPage() {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  const [step, setStep] = useState(1);
  const [categories, setCategories] = useState([]);
  const [skills, setSkills] = useState([]);
  const [skillsLoading, setSkillsLoading] = useState(false);

  const [locationMode, setLocationMode] = useState('area');
  const [selectedCity, setSelectedCity] = useState('');
  const [selectedArea, setSelectedArea] = useState('');
  const [selectedAreaCoords, setSelectedAreaCoords] = useState(null);
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');
  const [addressText, setAddressText] = useState('');

  const [categoryId, setCategoryId] = useState(() => Number(searchParams.get('categoryId')) || '');
  const [selectedSkillIds, setSelectedSkillIds] = useState([]);

  const [whenDate, setWhenDate] = useState('');
  const [whenTime, setWhenTime] = useState('');
  const [budget, setBudget] = useState('');
  const [radiusKm, setRadiusKm] = useState('10');
  const [minRating, setMinRating] = useState('');

  const [validationError, setValidationError] = useState(null);

  useEffect(() => {
    catalogueApi
      .getCategories()
      .then((catList) => setCategories(Array.isArray(catList) ? catList : []))
      .catch(() => setCategories([]));
  }, []);

  useEffect(() => {
    if (!categoryId) {
      return undefined;
    }
    let cancelled = false;
    catalogueApi
      .getCategorySkills(categoryId)
      .then((data) => {
        if (!cancelled) setSkills(Array.isArray(data) ? data : []);
      })
      .catch(() => {
        if (!cancelled) setSkills([]);
      })
      .finally(() => {
        if (!cancelled) setSkillsLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [categoryId]);

  const handleUseLocation = () => {
    if (!navigator.geolocation) {
      setValidationError('Geolocation is not supported in this browser.');
      return;
    }
    navigator.geolocation.getCurrentPosition(
      (pos) => {
        const lat = pos.coords.latitude;
        const lng = pos.coords.longitude;
        const nearest = findNearestCityArea(lat, lng);
        if (nearest) {
          setSelectedCity(nearest.city);
          setSelectedArea(nearest.area);
        }
        setLocationMode('coords');
        setLatitude(lat.toFixed(6));
        setLongitude(lng.toFixed(6));
        setValidationError(null);
      },
      () => setValidationError('Could not retrieve GPS coordinates. Please select your city and area.')
    );
  };

  const handleSwitchToArea = () => {
    setLocationMode('area');
    setLatitude('');
    setLongitude('');
    setValidationError(null);
  };

  const validateStep = (targetStep) => {
    setValidationError(null);
    if (targetStep === 1) {
      if (locationMode === 'area' && (!selectedCity || !selectedArea)) {
        setValidationError('Please select your city and area.');
        return false;
      }
      if (locationMode === 'coords' && (!latitude || !longitude)) {
        setValidationError('Please provide GPS coordinates or select your city and area.');
        return false;
      }
    }
    if (targetStep === 2) {
      if (!categoryId) {
        setValidationError('Please select a service category.');
        return false;
      }
    }
    if (targetStep === 3) {
      if (budget && Number(budget) < 0) {
        setValidationError('Budget cannot be negative.');
        return false;
      }
    }
    return true;
  };

  const handleNext = () => {
    if (validateStep(step)) {
      setStep((s) => Math.min(3, s + 1));
    }
  };

  const handleStepJump = (targetStep) => {
    if (targetStep < step) {
      setValidationError(null);
      setStep(targetStep);
    }
  };

  const handleSubmit = (e) => {
    e.preventDefault();
    if (!validateStep(3)) return;

    const params = new URLSearchParams();
    params.set('categoryId', String(categoryId));
    if (selectedSkillIds.length > 0) params.set('skills', selectedSkillIds.join(','));

    if (locationMode === 'area') {
      params.set('city', selectedCity);
      params.set('area', selectedArea);
      const resolved =
        selectedAreaCoords && selectedAreaCoords.latitude != null && selectedAreaCoords.longitude != null
          ? selectedAreaCoords
          : findAreaCoordinates(selectedCity, selectedArea);
      if (resolved) {
        params.set('lat', String(resolved.latitude));
        params.set('lng', String(resolved.longitude));
        params.set('locLabel', resolved.label || `${selectedArea}, ${selectedCity}`);
      }
    } else if (latitude && longitude) {
      params.set('lat', String(latitude));
      params.set('lng', String(longitude));
      params.set('locLabel', addressText.trim() || 'Your current location');
    }

    if (budget) params.set('budget', String(budget));
    if (minRating) params.set('minRating', String(minRating));
    if (radiusKm) params.set('radiusKm', String(radiusKm));
    if (whenDate) params.set('date', whenDate);
    if (whenTime) params.set('time', whenTime);

    navigate(`/search?${params.toString()}`);
  };

  const areaCoords =
    locationMode === 'area'
      ? (selectedAreaCoords && selectedAreaCoords.latitude != null && selectedAreaCoords.longitude != null
          ? selectedAreaCoords
          : findAreaCoordinates(selectedCity, selectedArea))
      : null;
  const selectedLocationLabel =
    locationMode === 'coords'
      ? latitude && longitude
        ? `GPS (${latitude}, ${longitude})`
        : 'Custom location'
      : areaCoords
        ? areaCoords.label
        : selectedCity || 'Not selected';

  const selectedCategoryName =
    categories.find((c) => String(c.id) === String(categoryId))?.name || 'Service Request';

  const selectedSkillNames = skills
    .filter((s) => selectedSkillIds.includes(s.id))
    .map((s) => s.name);

  const toggleSkill = (skillId) => {
    setSelectedSkillIds((prev) =>
      prev.includes(skillId) ? prev.filter((item) => item !== skillId) : [...prev, skillId]
    );
  };

  return (
    <div className="min-vh-100 d-flex flex-column" style={{ backgroundColor: 'var(--av-cream-alt)' }}>
      <header className="bg-white border-bottom py-3" style={{ borderColor: 'var(--av-border)' }}>
        <div className="container d-flex flex-wrap align-items-center justify-content-between gap-3">
          <div className="d-flex align-items-center" style={{ flex: '1 1 0' }}>
            <Link to="/" className="text-decoration-none">
              <BrandLogo />
            </Link>
          </div>

          <nav aria-label="Request progress" className="d-flex align-items-center justify-content-center gap-2 gap-md-3">
            {STEPS.map((s, idx) => {
              const isDone = step > s.num;
              const isActive = step === s.num;
              return (
                <div key={s.num} className="d-flex align-items-center gap-2">
                  <button
                    type="button"
                    onClick={() => handleStepJump(s.num)}
                    disabled={!isDone}
                    className={`d-inline-flex align-items-center gap-2 border-0 bg-transparent p-0 ${
                      isDone ? 'cursor-pointer' : ''
                    }`}
                    style={{ cursor: isDone ? 'pointer' : 'default' }}
                    aria-current={isActive ? 'step' : undefined}
                  >
                    <span
                      className={`av-stepper-dot d-inline-flex align-items-center justify-content-center ${
                        isActive ? 'is-active' : isDone ? 'is-done' : ''
                      }`}
                      style={{ width: 22, height: 22, fontSize: '0.72rem', fontWeight: 700 }}
                    >
                      {isDone ? (
                        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="#ffffff" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                          <polyline points="20 6 9 17 4 12" />
                        </svg>
                      ) : (
                        <span style={{ color: isActive ? 'var(--av-aubergine)' : 'var(--av-muted)' }}>
                          {s.num}
                        </span>
                      )}
                    </span>
                    <span
                      className={`small d-none d-md-inline ${
                        isActive ? 'fw-bold text-dark' : isDone ? 'fw-semibold text-dark' : 'text-muted'
                      }`}
                    >
                      {s.label}
                    </span>
                  </button>
                  {idx < STEPS.length - 1 && (
                    <div
                      className={`av-stepper-line ${isDone ? 'is-done' : ''}`}
                      style={{ width: 'clamp(44px, 6vw, 88px)', height: '2.5px' }}
                    />
                  )}
                </div>
              );
            })}
          </nav>

          <div className="d-flex align-items-center justify-content-end" style={{ flex: '1 1 0' }}>
            <Link to="/" className="av-btn av-btn-ghost btn-sm px-3 text-decoration-none">
              Exit
            </Link>
          </div>
        </div>
      </header>

      <main className="container py-4 py-md-5 flex-grow-1">
        <div className="row g-4 align-items-stretch">
          <div className="col-lg-8 d-flex">
            <form
              onSubmit={handleSubmit}
              className="bg-white border rounded-4 p-4 p-md-5 av-step-enter w-100 d-flex flex-column"
              style={{ borderColor: 'var(--av-border)', boxShadow: 'var(--av-shadow-sm)' }}
              key={step}
            >
              <div className="d-flex align-items-center justify-content-between gap-2 mb-2">
                <span className="av-tag av-tag-aubergine">
                  Step {step} of {STEPS.length}
                </span>
                {categoryId && (
                  <span className="small fw-semibold text-muted">{selectedCategoryName}</span>
                )}
              </div>

              {step === 1 && (
                <div className="d-flex flex-column gap-3 mt-2">
                  <div>
                    <h1 className="av-serif-heading h2 mb-1">Where do you need help?</h1>
                    <p className="text-muted small mb-0">
                      Select your city and area in Pakistan so we can match nearby verified professionals.
                    </p>
                  </div>

                  {locationMode === 'area' ? (
                    <LocationSelector
                      city={selectedCity}
                      area={selectedArea}
                      required
                      onChange={(loc) => {
                        setLocationMode('area');
                        setSelectedCity(loc.city);
                        setSelectedArea(loc.area);
                        setSelectedAreaCoords(
                          loc.latitude != null && loc.longitude != null
                            ? {
                                latitude: Number(loc.latitude),
                                longitude: Number(loc.longitude),
                                label: loc.label || `${loc.area}, ${loc.city}`,
                              }
                            : null
                        );
                      }}
                    />
                  ) : (
                    <div
                      className="p-3 rounded-3 d-flex align-items-center justify-content-between flex-wrap gap-2"
                      style={{ backgroundColor: 'var(--av-aubergine-soft)', border: '1px solid var(--av-border-strong)' }}
                    >
                      <div className="small">
                        <div className="fw-bold" style={{ color: 'var(--av-aubergine)' }}>
                          Using your current GPS location
                        </div>
                        <div className="text-muted">
                          Coordinates: {latitude}, {longitude}
                        </div>
                      </div>
                      <button
                        type="button"
                        onClick={handleSwitchToArea}
                        className="av-btn av-btn-outline btn-sm px-3"
                      >
                        Choose city &amp; area instead
                      </button>
                    </div>
                  )}

                  <div>
                    <label htmlFor="cust-address" className="form-label small fw-semibold">
                      Street or landmark (optional)
                    </label>
                    <input
                      id="cust-address"
                      type="text"
                      className="av-input av-input-pill"
                      placeholder="e.g. Street 4, Phase 2, near Main Boulevard"
                      value={addressText}
                      onChange={(e) => setAddressText(e.target.value)}
                    />
                  </div>

                  {locationMode === 'area' && (
                    <div className="d-flex flex-wrap align-items-center gap-2 pt-1">
                      <button
                        type="button"
                        onClick={handleUseLocation}
                        className="av-btn av-btn-outline av-btn-press btn-sm px-3 d-inline-flex align-items-center gap-2"
                      >
                        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                          <polygon points="3 11 22 2 13 21 11 13 3 11" />
                        </svg>
                        Use my current GPS location
                      </button>
                    </div>
                  )}
                </div>
              )}

              {step === 2 && (
                <div className="d-flex flex-column gap-3 mt-2">
                  <div>
                    <h1 className="av-serif-heading h2 mb-1">What service do you need?</h1>
                    <p className="text-muted small mb-0">
                      Pick a category and optionally narrow down the exact skills required.
                    </p>
                  </div>

                  <div>
                    <label htmlFor="cust-cat" className="form-label small fw-semibold">
                      Service category *
                    </label>
                    <select
                      id="cust-cat"
                      className="form-select av-select av-select-pill"
                      value={categoryId}
                      onChange={(e) => {
                        const val = e.target.value;
                        setCategoryId(val);
                        setSelectedSkillIds([]);
                        if (!val) {
                          setSkills([]);
                          setSkillsLoading(false);
                        } else {
                          setSkillsLoading(true);
                        }
                      }}
                    >
                      <option value="">Select a service category</option>
                      {categories.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name}
                        </option>
                      ))}
                    </select>
                  </div>

                  {categoryId && (
                    <div>
                      <div className="d-flex align-items-center justify-content-between mb-2">
                        <span className="small fw-semibold text-dark">
                          Specific skills in {selectedCategoryName} (optional)
                        </span>
                        {selectedSkillIds.length > 0 && (
                          <button
                            type="button"
                            onClick={() => setSelectedSkillIds([])}
                            className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
                            style={{ color: 'var(--av-aubergine)' }}
                          >
                            Clear ({selectedSkillIds.length})
                          </button>
                        )}
                      </div>

                      {skillsLoading ? (
                        <div className="small text-muted py-2">Loading skills...</div>
                      ) : skills.length === 0 ? (
                        <div className="small text-muted py-2">
                          No sub-skills listed for this category. You can continue to the next step.
                        </div>
                      ) : (
                        <div className="d-flex flex-wrap gap-2">
                          {skills.map((skill) => {
                            const checked = selectedSkillIds.includes(skill.id);
                            return (
                              <button
                                key={skill.id}
                                type="button"
                                aria-pressed={checked}
                                onClick={() => toggleSkill(skill.id)}
                                className={`av-tag border px-3 py-2 av-btn-press ${
                                  checked ? 'av-tag-aubergine' : 'bg-white text-dark'
                                }`}
                                style={{
                                  cursor: 'pointer',
                                  borderColor: checked ? 'var(--av-aubergine)' : 'var(--av-border)',
                                }}
                              >
                                {checked && (
                                  <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                                    <polyline points="20 6 9 17 4 12" />
                                  </svg>
                                )}
                                {skill.name}
                              </button>
                            );
                          })}
                        </div>
                      )}
                    </div>
                  )}
                </div>
              )}

              {step === 3 && (
                <div className="d-flex flex-column gap-3 mt-2">
                  <div>
                    <h1 className="av-serif-heading h2 mb-1">Schedule &amp; budget</h1>
                    <p className="text-muted small mb-0">
                      Leave fields blank if your schedule or budget is flexible.
                    </p>
                  </div>

                  <div className="row g-3">
                    <div className="col-md-6">
                      <label htmlFor="cust-date" className="form-label small fw-semibold">
                        Preferred date
                      </label>
                      <input
                        id="cust-date"
                        type="date"
                        className="av-input av-input-pill"
                        value={whenDate}
                        onChange={(e) => setWhenDate(e.target.value)}
                      />
                    </div>
                    <div className="col-md-6">
                      <label htmlFor="cust-time" className="form-label small fw-semibold">
                        Preferred time (PKT)
                      </label>
                      <input
                        id="cust-time"
                        type="time"
                        className="av-input av-input-pill"
                        value={whenTime}
                        onChange={(e) => setWhenTime(e.target.value)}
                      />
                    </div>
                  </div>

                  <div className="pt-2">
                    <h2 className="h6 fw-bold mb-2">Budget &amp; search preferences</h2>
                    <div className="d-flex flex-wrap gap-2 mb-3">
                      {BUDGET_PRESETS.map((preset) => {
                        const active = String(budget) === String(preset);
                        return (
                          <button
                            key={preset}
                            type="button"
                            onClick={() => setBudget(active ? '' : String(preset))}
                            className={`av-tag border px-3 py-1 ${
                              active ? 'av-tag-aubergine' : 'bg-white text-dark'
                            }`}
                            style={{ cursor: 'pointer' }}
                          >
                            Up to {formatPkr(preset)}
                          </button>
                        );
                      })}
                    </div>

                    <div className="row g-3">
                      <div className="col-md-4">
                        <label htmlFor="cust-budget" className="form-label small fw-semibold">
                          Max budget (PKR)
                        </label>
                        <input
                          id="cust-budget"
                          type="number"
                          min="0"
                          step="500"
                          placeholder="e.g. 3000"
                          className="av-input av-input-pill"
                          value={budget}
                          onChange={(e) => setBudget(e.target.value)}
                        />
                      </div>
                      <div className="col-md-4">
                        <label htmlFor="cust-radius" className="form-label small fw-semibold">
                          Search radius
                        </label>
                        <select
                          id="cust-radius"
                          className="form-select av-select av-select-pill"
                          value={radiusKm}
                          onChange={(e) => setRadiusKm(e.target.value)}
                        >
                          <option value="5">Up to 5 km</option>
                          <option value="10">Up to 10 km</option>
                          <option value="20">Up to 20 km</option>
                          <option value="50">Up to 50 km</option>
                        </select>
                      </div>
                      <div className="col-md-4">
                        <label htmlFor="cust-rating" className="form-label small fw-semibold">
                          Minimum rating
                        </label>
                        <select
                          id="cust-rating"
                          className="form-select av-select av-select-pill"
                          value={minRating}
                          onChange={(e) => setMinRating(e.target.value)}
                        >
                          <option value="">Any rating</option>
                          <option value="3.5">3.5+ stars</option>
                          <option value="4">4.0+ stars</option>
                          <option value="4.5">4.5+ stars</option>
                        </select>
                      </div>
                    </div>
                  </div>
                </div>
              )}

              <ErrorBanner error={validationError} className="mt-3" />

              <div
                className="d-flex align-items-center justify-content-between mt-auto pt-4 border-top"
                style={{ borderColor: 'var(--av-border)' }}
              >
                {step > 1 ? (
                  <button
                    type="button"
                    onClick={() => {
                      setValidationError(null);
                      setStep((s) => s - 1);
                    }}
                    className="av-btn av-btn-ghost"
                  >
                    Back
                  </button>
                ) : (
                  <span />
                )}

                {step < 3 ? (
                  <button
                    type="button"
                    onClick={handleNext}
                    className="av-btn av-btn-aubergine av-btn-press px-4"
                  >
                    Continue
                  </button>
                ) : (
                  <button
                    type="submit"
                    className="av-btn av-btn-aubergine av-btn-press px-4"
                  >
                    Find matching providers
                  </button>
                )}
              </div>
            </form>
          </div>

          <div className="col-lg-4 d-flex">
            <aside
              className="av-card overflow-hidden bg-white w-100 d-flex flex-column"
              style={{ borderColor: 'var(--av-border)' }}
            >
              <div
                className="av-card-gradient p-4 d-flex flex-column justify-content-end"
                style={{ minHeight: 120, borderRadius: 0 }}
              >
                <div className="small opacity-75">Request summary</div>
                <div className="av-serif-heading h5 mb-0 mt-1 text-white">
                  {categoryId ? selectedCategoryName : 'New service request'}
                </div>
              </div>

              <div className="p-4 d-flex flex-column flex-grow-1">
                <div className="d-flex flex-column gap-3 small">
                  <div className="d-flex align-items-start justify-content-between gap-2">
                    <div>
                      <div className="text-muted">Location</div>
                      <div className="fw-semibold text-dark">{selectedLocationLabel}</div>
                      {addressText.trim() && (
                        <div className="text-muted" style={{ fontSize: '0.78rem' }}>
                          {addressText.trim()}
                        </div>
                      )}
                    </div>
                    {step > 1 && (
                      <button
                        type="button"
                        onClick={() => handleStepJump(1)}
                        className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
                        style={{ color: 'var(--av-aubergine)' }}
                      >
                        Edit
                      </button>
                    )}
                  </div>

                  <div className="d-flex align-items-start justify-content-between gap-2 pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                    <div>
                      <div className="text-muted">Category &amp; skills</div>
                      <div className="fw-semibold text-dark">
                        {categoryId
                          ? selectedSkillNames.length > 0
                            ? `${selectedCategoryName} (${selectedSkillNames.join(', ')})`
                            : selectedCategoryName
                          : 'Not selected'}
                      </div>
                    </div>
                    {step > 2 && (
                      <button
                        type="button"
                        onClick={() => handleStepJump(2)}
                        className="btn btn-link btn-sm p-0 text-decoration-none fw-semibold"
                        style={{ color: 'var(--av-aubergine)' }}
                      >
                        Edit
                      </button>
                    )}
                  </div>

                  <div className="pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                    <div className="text-muted">Date and time</div>
                    <div className="fw-semibold text-dark">
                      {whenDate ? `${whenDate}${whenTime ? ` at ${whenTime}` : ''}` : 'Flexible'}
                    </div>
                  </div>

                  <div className="pt-2 border-top" style={{ borderColor: 'var(--av-border)' }}>
                    <div className="text-muted">Budget &amp; filters</div>
                    <div className="fw-semibold text-dark">
                      {budget ? `Up to ${formatPkr(Number(budget))}` : 'Any budget'}
                      {` · ${radiusKm} km`}
                      {minRating ? ` · ${minRating}+ stars` : ''}
                    </div>
                  </div>
                </div>
              </div>
            </aside>
          </div>
        </div>
      </main>
    </div>
  );
}
